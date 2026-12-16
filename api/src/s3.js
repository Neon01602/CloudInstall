import {
 S3Client, CreateMultipartUploadCommand, UploadPartCommand, CompleteMultipartUploadCommand,
 AbortMultipartUploadCommand, GetObjectCommand, DeleteObjectCommand
} from "@aws-sdk/client-s3";
import { getSignedUrl } from "@aws-sdk/s3-request-presigner";

const bucket = process.env.S3_BUCKET;
export const s3 = new S3Client({ region: process.env.AWS_REGION || "ap-south-1" });
export function requireBucket() { if (!bucket) throw new Error("S3_BUCKET is not configured"); return bucket; }
export async function createMultipart(key, contentType) {
 return s3.send(new CreateMultipartUploadCommand({ Bucket: requireBucket(), Key: key, ContentType: contentType || "application/octet-stream", ServerSideEncryption: "AES256" }));
}
export async function signPart(key, uploadId, partNumber) {
 return getSignedUrl(s3, new UploadPartCommand({ Bucket: requireBucket(), Key: key, UploadId: uploadId, PartNumber: partNumber }), { expiresIn: 900 });
}
export async function completeMultipart(key, uploadId, parts) {
 return s3.send(new CompleteMultipartUploadCommand({ Bucket: requireBucket(), Key: key, UploadId: uploadId, MultipartUpload: { Parts: parts.map(p => ({ ETag: p.etag, PartNumber: p.partNumber })) } }));
}
export async function abortMultipart(key, uploadId) {
 return s3.send(new AbortMultipartUploadCommand({ Bucket: requireBucket(), Key: key, UploadId: uploadId }));
}
export async function signedRead(key) {
 return getSignedUrl(s3, new GetObjectCommand({ Bucket: requireBucket(), Key: key }), { expiresIn: 300 });
}
export async function removeObject(key) {
 return s3.send(new DeleteObjectCommand({ Bucket: requireBucket(), Key: key }));
}
