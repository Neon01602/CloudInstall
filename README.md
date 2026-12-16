# CloudInstall

CloudInstall is a cloud software library: upload software folders to private cloud storage and access your package library from a Windows computer.

## Repository layout

- `web/` — React + TypeScript website (account creation, sign-in, package creation, folder upload UI).
- `api/` — Express API, SQLite metadata, authentication and S3 multipart-upload signing.
- `agent/` — Windows .NET desktop agent (package browser and range-cache test stage).
- `.github/workflows/windows-agent.yml` — builds a self-contained Windows x64 executable.

## Current implementation status

The website and API scaffold are committed. The Stage 2 Windows agent adds account sign-in, package listing, package-file browsing, S3 byte-range reads and a local range cache. **It does not yet mount a virtual drive or execute cloud-hosted installers.** The WinFsp filesystem adapter, installer launch flow and end-to-end tests are still required. The GitHub Actions executable remains a development build, not the final installer agent.

A normal website cannot launch EXE files or install software into local Windows folders. The Windows agent is mandatory for that capability. Windows security prompts and installer elevation requirements cannot be bypassed.

## Architecture

- One Ubuntu EC2 instance hosts the API and built website.
- One private S3 bucket stores uploaded files.
- SQLite stores user/package metadata on the EC2 EBS volume.
- The browser uploads directly to S3 using presigned multipart URLs; large file bodies do not pass through EC2.
- The future Windows virtual filesystem agent will request authorized byte ranges from S3 and cache blocks locally.

## Local development

1. Copy `.env.example` to `.env` and set a random JWT secret (32+ characters), AWS region and private bucket.
2. In `api/`: `npm install`, then `npm run dev`.
3. In `web/`: `npm install`, then `npm run dev`.
4. Configure the S3 CORS policy in `infra/s3-cors.json` for the exact website origin.

See `docs/architecture.md` and `docs/deployment.md`. Do not expose the S3 bucket publicly. Prefer an EC2 IAM instance role over long-lived AWS keys.
