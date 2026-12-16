# Architecture

1. React web client authenticates against the API.
2. API stores users and package/file metadata in SQLite.
3. Package bytes are uploaded directly from the browser to a private S3 bucket using short-lived presigned multipart-upload URLs. The API does not proxy large file bodies.
4. The Windows agent authenticates to the API and obtains authorized object access.
5. The Windows agent is the local execution boundary. A virtual filesystem driver is required to expose remote files as a Windows drive; a browser alone cannot do this.

## Object key layout

`users/{userId}/packages/{packageId}/{relativePath}`

S3 bucket must remain private. Enable bucket-owner-enforced object ownership, block all public access, and use encryption at rest. The API's IAM role should be restricted to this bucket and required multipart/object operations.

## 150 GB behavior

Multipart upload supports large files and retries. A virtual filesystem can fetch byte ranges on demand and cache blocks. An installer may still read most or all of its source files, so network transfer can approach the package's full size. Installed application files consume local disk space.

## Current implementation boundary

The initial scaffold provides the web application, API authentication, package metadata, presigned multipart upload workflow and GitHub Actions agent build. The WinFsp filesystem adapter is a separate native integration step and must be implemented and tested against real installers before claiming transparent cloud-drive installation. Do not distribute an agent build as a working virtual drive until that adapter is complete.
