# Deployment outline

## AWS resources

- One Ubuntu EC2 instance for Nginx, Node.js API and static web assets.
- One private S3 bucket for package objects.
- One EBS volume for the OS and SQLite database.
- One EC2 instance profile/IAM role for S3 access.

No RDS, Lambda, ECS or CloudFront is required for the first deployment.

## IAM

Attach an instance role scoped to the configured bucket. Required operations include multipart upload create/upload-part/complete/abort, GetObject, HeadObject, DeleteObject and ListBucket limited to the application's prefixes. The API must enforce user ownership before signing any request.

## Run locally

1. Install Node.js 20 or newer.
2. Copy `.env.example` to `.env` and configure values.
3. In `web/`, run `npm install` and `npm run dev`.
4. In `api/`, run `npm install` and `npm run dev`.

Do not expose the SQLite database or S3 bucket publicly. Use HTTPS in production. Set a strong unique JWT_SECRET. Back up SQLite and define a retention/deletion policy.
