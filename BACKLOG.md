# Backlog

## Planned work

- Migrate consuming applications and deployments to a current .NET 10 servicing release before adopting BookshelfReader 4.0.0. Configure production API keys explicitly; the reference host now requires them by default. Consumer applications and deployment environments are outside this repository.
- Run representative bookshelf photos against each provider (Claude, OpenAI, and Gemini) with authorized live credentials, and repeat before any release that changes provider requests, prompts, or default models. No live run is recorded for the provider changes released in 4.0.0, such as Gemini's new default model; 4.1.0 did not change provider behavior. The automated suite uses offline HTTP handlers and cannot establish real model availability, recognition quality, or account access. Keep model overrides current with provider retirement schedules.
- Open the 4.1.0 export's files in desktop Excel, Numbers, and Google Sheets, including a cumulative session download from before-forever-after. The `.xlsx` output passes the Office Open XML schema validator and reads back correctly in openpyxl, and both formats download correctly in Chromium, but none of those apps has opened them yet.

## Known defects

No additional confirmed defects are recorded from the October 22, 2026 maintenance pass. Windows-only image preprocessing is an intentional package limitation, documented in the integration guide.
