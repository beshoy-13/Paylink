# ADR-004: Authentication (JWT Bearer vs Cookie Sessions vs External Identity Provider)

## Status

Accepted.

## Date

2026-12-18

## Context

PayLink needs real authentication for its API. Until now a temporary fail-closed scheme (`PayLinkFailClosed`) rejected every request, which kept the API safe but unusable. The Accounts module already stores accounts with PBKDF2 password hashes and exposes registration and account management. A login flow must turn a verified email/password pair into a credential the API accepts on subsequent requests.

Constraints:

- Accounts must not reference ASP.NET Core or JWT packages (hexagonal rule).
- The API already uses `[Authorize]` and role-based policies (`Admin`, `Support`, etc.).
- Integration tests use a fake `IntegrationTest` scheme that injects a role; that path must keep working.
- No refresh tokens, logout, or external IdP integration is in scope yet.

## Options Considered

### Option 1: Cookie sessions (server-side sessions)

The API issues an opaque session cookie and stores session state server-side (in memory or a database). Each request reads the cookie and looks up the session.

Pros: easy revocation, no token parsing on the client, small request payloads.

Cons: requires shared session storage for horizontal scaling, complicates CORS and mobile clients, and couples the API to a session store. PayLink has no session infrastructure. Cookies also need CSRF protection for browser clients.

### Option 2: External identity provider (OIDC/OAuth2)

Delegate authentication to an external IdP (Keycloak, Auth0, Entra ID). The API validates tokens issued by that provider.

Pros: offloads password storage, MFA, and account lifecycle; industry-standard.

Cons: adds an external dependency and operational complexity disproportionate to a student project. Accounts already owns user records and password hashes, so moving identity out would split ownership and require account linking. Out of scope for this PR.

### Option 3: JWT bearer tokens (self-issued)

The API issues its own signed JWT on login and validates it on each request via the JwtBearer middleware. Accounts stays the source of truth for credentials; a small `ITokenService` in the API layer signs tokens using `System.IdentityModel.Tokens.Jwt`.

Pros: stateless, no session store, works for web and mobile clients, fits the existing `[Authorize]`/role model, and keeps the domain module free of JWT dependencies.

Cons: no built-in revocation (mitigated by short 15-minute lifetime), and key management is the operator's responsibility.

## Decision

Use self-issued JWT bearer tokens (Option 3).

- Login: `POST /api/v1/auth/login` (anonymous) validates credentials through `IAccountService.AuthenticateAsync` and issues a token via `ITokenService`.
- Token: HMAC-SHA256, 15-minute lifetime (configurable), claims `ClaimTypes.NameIdentifier` (account id), `ClaimTypes.Role`, `jti`, `iat`. Uses `TimeProvider`.
- Validation: issuer, audience, signature, lifetime, 30 s clock skew.
- Configuration: `Jwt:Issuer`, `Jwt:Audience`, `Jwt:Key` (>= 32 bytes), `Jwt:AccessTokenMinutes`. Fail fast at startup unless in the test host.
- Rate limiting: built-in fixed-window per IP on the login endpoint.
- Password hashing stays in Accounts via a new `PasswordHasher` (600,000 PBKDF2-SHA256 iterations, `FixedTimeEquals`, rehash on login).

## Consequences

- Stateless authentication; no revocation until refresh tokens are added (follow-up).
- Key must be provided and rotated by operators; a dummy value ships in `.env.example`.
- The `IntegrationTest` fake scheme remains available to tests.
- Out of scope: refresh tokens, logout/revocation, ownership checks on `/accounts/{id}`, agent-id-from-token, email verification, password reset.