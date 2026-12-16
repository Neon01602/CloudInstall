# CloudInstall

CloudInstall is a cloud software library with a Windows companion agent. Upload software packages to private object storage, browse them from the web, and make package files available to a local Windows installer through an on-demand virtual drive.

## Project status

Initial application scaffold. The web app and API are under `web/`; the Windows agent is under `agent/`; deployment and build automation are under `infra/` and `.github/`.

## Important platform constraint

A browser cannot execute Windows installers or mount cloud files as a local drive. The Windows agent is required for local installation. The agent must be installed and authorized by the Windows user, and Windows may request elevation for installers that need it. The agent will never execute uploaded installers on the cloud server.

## Planned architecture

- React + TypeScript web application
- Node.js + Express API
- Private Amazon S3 bucket for package files
- SQLite metadata database
- Windows .NET agent for package mounting and local installer launch
- GitHub Actions build for the Windows agent

See `docs/architecture.md` and `docs/deployment.md`.