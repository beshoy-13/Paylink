## What and why

Replaces the temporary fail-closed authentication scheme with real JWT bearer authentication. Adds a login endpoint that issues short-lived tokens, password hashing/verification in the Accounts module, and per-IP rate limiting on login. Keeps the existing `[Authorize]` and role policies working and preserves the `IntegrationTest` fake scheme used by tests.

## How to test

Run the test suite:

```
dotnet build
dotnet test
dotnet format --verify-no-changes
```

Manual curl example:

```
# Login
curl -X POST http://localhost:8080/api/v1/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"user@example.com","password":"Passw0rd!"}'

# Authenticated call
curl http://localhost:8080/api/v1/accounts/{id} \
  -H "Authorization: Bearer <accessToken>"
```

## Out-of-scope follow-ups

- Refresh tokens and logout/token revocation.
- Ownership checks on `/accounts/{id}` and wallet endpoints.
- Agent-id-from-token for agent cash top-ups.
- Email verification and password reset.

## Checklist

- [x] Tests added or updated and passing locally
- [x] I understand every line in this PR
- [x] AI wrote more than half of this change? Tool: Codebuff (Buffy)
- [ ] Reviewer ran the code (or rendered the diagrams)