import "dotenv/config";
import express from "express";
import cors from "cors";
import helmet from "helmet";
import bcrypt from "bcryptjs";
import jwt from "jsonwebtoken";
import { randomUUID } from "node:crypto";
import { z } from "zod";
import { db } from "./db.js";
import { requireAuth } from "./auth.js";
import { createMultipart, signPart, completeMultipart, abortMultipart, signedRead, removeObject, requireBucket } from "./s3.js";

const app = express();
app.use(helmet());
app.use(cors({ origin: process.env.WEB_ORIGIN?.split(",") || "http://localhost:5173" }));
app.use(express.json({ limit: "2mb" }));
const now = () => new Date().toISOString();
const safeEmail = z.string().email().max(254);
const getOwnedPackage = (packageId, userId) => db.prepare("SELECT * FROM packages WHERE id=? AND user_id=?").get(packageId, userId);

app.get("/api/health", (_req,res) => res.json({ ok:true, service:"cloudinstall-api" }));
app.post("/api/auth/register", async (req,res) => {
 const parsed = z.object({ email:safeEmail, password:z.string().min(12).max(200) }).safeParse(req.body);
 if (!parsed.success) return res.status(400).json({ error:"Use a valid email and a password of at least 12 characters." });
 try {
  const id=randomUUID(), hash=await bcrypt.hash(parsed.data.password,12);
  db.prepare("INSERT INTO users(id,email,password_hash,created_at) VALUES(?,?,?,?)").run(id,parsed.data.email.toLowerCase(),hash,now());
  const token=jwt.sign({ sub:id, email:parsed.data.email.toLowerCase() },process.env.JWT_SECRET,{ expiresIn:"7d" });
  res.status(201).json({ token, user:{ id,email:parsed.data.email.toLowerCase() } });
 } catch { res.status(409).json({ error:"An account with this email may already exist." }); }
});
app.post("/api/auth/login", async (req,res) => {
 const parsed=z.object({ email:safeEmail,password:z.string().min(1).max(200) }).safeParse(req.body);
 if(!parsed.success) return res.status(400).json({error:"Invalid credentials"});
 const user=db.prepare("SELECT * FROM users WHERE email=?").get(parsed.data.email.toLowerCase());
 if(!user || !(await bcrypt.compare(parsed.data.password,user.password_hash))) return res.status(401).json({error:"Invalid email or password"});
 const token=jwt.sign({sub:user.id,email:user.email},process.env.JWT_SECRET,{expiresIn:"7d"});
 res.json({token,user:{id:user.id,email:user.email}});
});
app.use("/api",requireAuth);

app.get("/api/packages", (req,res) => {
 const rows=db.prepare("SELECT id,name,total_bytes,created_at FROM packages WHERE user_id=? ORDER BY created_at DESC").all(req.user.sub);
 res.json({packages:rows});
});
app.post("/api/packages", (req,res) => {
 const parsed=z.object({name:z.string().trim().min(1).max(160)}).safeParse(req.body);
 if(!parsed.success) return res.status(400).json({error:"Package name is required"});
 const id=randomUUID();
 db.prepare("INSERT INTO packages(id,user_id,name,created_at) VALUES(?,?,?,?)").run(id,req.user.sub,parsed.data.name,now());
 res.status(201).json({package:{id,name:parsed.data.name,total_bytes:0}});
});
app.get("/api/packages/:id/files", (req,res) => {
 if(!getOwnedPackage(req.params.id,req.user.sub)) return res.sendStatus(404);
 const files=db.prepare("SELECT id,relative_path,size_bytes,content_type FROM package_files WHERE package_id=? ORDER BY relative_path").all(req.params.id);
 res.json({files});
});
app.post("/api/packages/:id/uploads/initiate", async (req,res,next) => {
 try {
  const pkg=getOwnedPackage(req.params.id,req.user.sub); if(!pkg) return res.sendStatus(404);
  const p=z.object({relativePath:z.string().min(1).max(1024),sizeBytes:z.number().int().positive().max(5*1024**4),contentType:z.string().max(200).optional()}).safeParse(req.body);
  if(!p.success || p.data.relativePath.startsWith("/") || p.data.relativePath.split(/[\\/]/).includes("..")) return res.status(400).json({error:"Invalid file metadata"});
  const key=`users/${req.user.sub}/packages/${pkg.id}/${p.data.relativePath.replaceAll("\\","/")}`;
  const created=await createMultipart(key,p.data.contentType);
  const fileId=randomUUID();
  db.prepare("INSERT INTO package_files(id,package_id,relative_path,object_key,size_bytes,content_type,created_at) VALUES(?,?,?,?,?,?,?) ON CONFLICT(package_id,relative_path) DO UPDATE SET id=excluded.id,object_key=excluded.object_key,size_bytes=excluded.size_bytes,content_type=excluded.content_type,created_at=excluded.created_at")
   .run(fileId,pkg.id,p.data.relativePath.replaceAll("\\","/"),key,p.data.sizeBytes,p.data.contentType||null,now());
  const partSize = Math.max(64 * 1024 * 1024, Math.ceil(p.data.sizeBytes / 10000 / (1024 * 1024)) * 1024 * 1024);\n  res.status(201).json({fileId,key,uploadId:created.UploadId,partSize});
 } catch(e){next(e);}
});
app.post("/api/packages/:id/uploads/:fileId/part-url", async(req,res,next)=>{
 try{
  const pkg=getOwnedPackage(req.params.id,req.user.sub); if(!pkg)return res.sendStatus(404);
  const file=db.prepare("SELECT * FROM package_files WHERE id=? AND package_id=?").get(req.params.fileId,pkg.id); if(!file)return res.sendStatus(404);
  const p=z.object({uploadId:z.string().min(1),partNumber:z.number().int().min(1).max(10000)}).safeParse(req.body); if(!p.success)return res.status(400).json({error:"Invalid part"});
  res.json({url:await signPart(file.object_key,p.data.uploadId,p.data.partNumber)});
 }catch(e){next(e);}
});
app.post("/api/packages/:id/uploads/:fileId/complete",async(req,res,next)=>{
 try{
  const pkg=getOwnedPackage(req.params.id,req.user.sub);if(!pkg)return res.sendStatus(404);
  const file=db.prepare("SELECT * FROM package_files WHERE id=? AND package_id=?").get(req.params.fileId,pkg.id);if(!file)return res.sendStatus(404);
  const p=z.object({uploadId:z.string().min(1),parts:z.array(z.object({partNumber:z.number().int().min(1),etag:z.string().min(1)})).min(1).max(10000)}).safeParse(req.body);
  if(!p.success)return res.status(400).json({error:"Invalid multipart completion"});
  const out=await completeMultipart(file.object_key,p.data.uploadId,p.data.parts);
  db.prepare("UPDATE package_files SET etag=? WHERE id=?").run(out.ETag||null,file.id);
  db.prepare("UPDATE packages SET total_bytes=(SELECT COALESCE(SUM(size_bytes),0) FROM package_files WHERE package_id=?) WHERE id=?").run(pkg.id,pkg.id);
  res.json({ok:true,etag:out.ETag});
 }catch(e){next(e);}
});
app.post("/api/packages/:id/uploads/:fileId/abort",async(req,res,next)=>{
 try{
  const pkg=getOwnedPackage(req.params.id,req.user.sub);if(!pkg)return res.sendStatus(404);
  const file=db.prepare("SELECT * FROM package_files WHERE id=? AND package_id=?").get(req.params.fileId,pkg.id);if(!file)return res.sendStatus(404);
  const p=z.object({uploadId:z.string().min(1)}).safeParse(req.body);if(!p.success)return res.status(400).json({error:"Invalid upload ID"});
  await abortMultipart(file.object_key,p.data.uploadId);res.json({ok:true});
 }catch(e){next(e);}
});
app.get("/api/packages/:id/files/:fileId/read-url",async(req,res,next)=>{
 try{
  const pkg=getOwnedPackage(req.params.id,req.user.sub);if(!pkg)return res.sendStatus(404);
  const file=db.prepare("SELECT * FROM package_files WHERE id=? AND package_id=?").get(req.params.fileId,pkg.id);if(!file)return res.sendStatus(404);
  res.json({url:await signedRead(file.object_key),expiresIn:300});
 }catch(e){next(e);}
});
app.delete("/api/packages/:id",async(req,res,next)=>{
 try{
  const pkg=getOwnedPackage(req.params.id,req.user.sub);if(!pkg)return res.sendStatus(404);
  const files=db.prepare("SELECT id,object_key FROM package_files WHERE package_id=?").all(pkg.id);
  for(const f of files) await removeObject(f.object_key);
  db.prepare("DELETE FROM packages WHERE id=? AND user_id=?").run(pkg.id,req.user.sub);
  res.json({ok:true});
 }catch(e){next(e);}
});
app.use((err,_req,res,_next)=>{console.error(err);res.status(500).json({error:"Server error"});});
const port=Number(process.env.PORT||4000);
app.listen(port,()=>console.log(`CloudInstall API listening on :${port}`));
