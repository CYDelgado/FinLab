# ADR 0001 — Local-first modular monolith

Status: Implemented in v0.2.6

**Context:** Documents contain sensitive financial information. The application is intended for one user and must run without hosted services.

**Decision:** A single localhost ASP.NET Core process serves the built React client and stores data in local SQLite; shared inspection logic lives in a Core library and is reused by the CLI.

**Alternatives considered:** Hosted API/database (convenient remote access, more sensitive-data exposure and operations); independently deployed services (separate scaling, network and coordination overhead); desktop-only UI (native integration, less convenient existing web stack).

**Consequences:** One installation and transactional persistence are sufficient. Local machine access is the trust boundary; there is no remote authentication or app-layer encryption. Do not expose the port. Revisit only when multi-user requirements or independent scaling justify the cost.
