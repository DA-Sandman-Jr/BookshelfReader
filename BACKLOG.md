# Backlog

## Planned work

- Migrate consuming applications and deployments to a current .NET 10 servicing release before adopting BookshelfReader 4.0.0. Configure production API keys explicitly; the reference host now requires them by default. Consumer applications and deployment environments are outside this repository.
- Before publishing 4.0.0, run representative bookshelf photos against each configured provider with authorized live credentials. The automated suite uses offline HTTP handlers and cannot establish real model availability, recognition quality, or account access. Keep model overrides current with provider retirement schedules.

- Publish 4.1.0 (push a `v4.1.0` tag) before deploying before-forever-after's download buttons. The site restores `BookshelfReader` `4.*` from NuGet, so `POST /api/bookshelf/export` only exists there once 4.1.0 is published and the site is redeployed; until then its download buttons get a `404`. The export's Excel output has been checked against the Office Open XML schema validator and openpyxl but not yet opened in desktop Excel, Numbers, or Google Sheets.

## Known defects

No additional confirmed defects are recorded from the October 22, 2026 maintenance pass. Windows-only image preprocessing is an intentional package limitation, documented in the integration guide.
