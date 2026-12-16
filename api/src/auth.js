import jwt from "jsonwebtoken";
export function requireAuth(req, res, next) {
 const header = req.headers.authorization || "";
 const token = header.startsWith("Bearer ") ? header.slice(7) : "";
 try {
  if (!process.env.JWT_SECRET || process.env.JWT_SECRET.length < 32) throw new Error("JWT_SECRET must be at least 32 characters");
  req.user = jwt.verify(token, process.env.JWT_SECRET);
  next();
 } catch { res.status(401).json({ error: "Authentication required" }); }
}
