# DmartMDWDemo

Minimal ASP.NET Core 10 host that demonstrates direct integration with a
**dmart**-managed PostgreSQL database via the
[`Dmart.SqlAdapter`](DmartMDWDemo/Dmart.SqlAdapter/README.md) SDK. JWT
validation is wired to match the `csdmart` server (HS256, zero clock skew,
`NameClaimType = sub`) so a token issued by a live dmart server
authenticates demo requests verbatim.

---

## What this demo shows

- **Wiring** the `Dmart.SqlAdapter` SDK into a fresh ASP.NET Core app:
  `DmartDb` → `PermissionEngine` → `DmartSqlAdapter` registered as
  singletons.
- **RBAC enforcement** end-to-end — reads gate on `view`, writes gate on
  `create`/`update`/`delete`, queries filter by `query_policies`.
  Unauthorized calls return `403`; the SDK's
  `DmartPermissionDeniedException` is converted to an HTTP 403 with a
  structured body via a single-line middleware.
- **JWT validation** identical to dmart's: the demo accepts any bearer
  token issued by `csdmart`'s `/user/login` against the same `JwtSecret`.
- **Endpoint surface** mirroring the most-used dmart API verbs:
  `GET /dmart/spaces`, `GET /dmart/me`, `GET /dmart/entry/{space}/{subpath}/{shortname}`,
  `GET /dmart/query/{space}/{subpath}`, `POST /dmart/entry`,
  `DELETE /dmart/entry/{space}/{subpath}/{shortname}`,
  `GET /dmart/user/{shortname}`.

---

## Prerequisites

1. **.NET 10 SDK** — `dotnet --version` should print `10.x`.
2. **PostgreSQL** with a dmart schema in place. The schema is created by
   the dmart server's `SchemaInitializer` (or Python's `create_tables.py`).
   Run the dmart server against your database **once** to bootstrap the
   tables (`entries`, `users`, `spaces`, `roles`, `permissions`,
   `user_permissions_cache`, …) — this demo does NOT create the schema.
3. **A dmart server** (optional but recommended): to issue JWTs you can
   either run `csdmart` locally on port 5099 or import a token from any
   dmart instance that signs with the same `JwtSecret`.

---

## Configuration

Edit `DmartMDWDemo/appsettings.json`. The `Dmart` section mirrors the
shape from `csdmart/appsettings.json` so values can be pasted across
unchanged:

```json
"Dmart": {
  "DatabaseHost":     "localhost",
  "DatabasePort":     5432,
  "DatabaseUsername": "postgres",
  "DatabasePassword": "changeme",
  "DatabaseName":     "dmart",
  "DatabasePoolSize": 10,
  "DatabaseMaxOverflow": 10,

  "JwtSecret":   "change-me-change-me-change-me-32b-minimum-length",
  "JwtIssuer":   "dmart",
  "JwtAudience": "dmart",
  "JwtAccessExpires": 3600,
  "JwtRefreshDays":   30
}
```

| Key | Effect |
|---|---|
| `DatabaseHost` / `DatabasePort` / `DatabaseUsername` / `DatabasePassword` / `DatabaseName` | Postgres connection target. |
| `DatabasePoolSize`, `DatabaseMaxOverflow` | Combined into Npgsql's `MaxPoolSize`. |
| `JwtSecret` | **≥ 32 bytes**; HS256 signing key. Boot fails fast otherwise. Must match the secret your dmart server signs with. |
| `JwtIssuer`, `JwtAudience` | Validated on every request. Defaults `"dmart"`/`"dmart"`. |
| `JwtAccessExpires` | Seconds, used by dmart for issuance — informational here. |

To override with environment variables (Docker / Kubernetes):

```bash
export Dmart__DatabasePassword='from-vault'
export Dmart__JwtSecret='real-secret-32-bytes-minimum-1234'
```

---

## Run

```bash
cd DmartMDWDemo
dotnet run
# → Now listening on: http://localhost:5240
```

Health check (anonymous calls reject — every `/dmart/*` endpoint requires
a token):

```bash
curl -i http://localhost:5240/dmart/spaces
# HTTP/1.1 401 Unauthorized
```

---

## Authenticate

Obtain a token from a running dmart server. With `csdmart` on port 5099
(see `curl.sh` in that repo for the live login shape):

```bash
TOKEN=$(curl -s http://localhost:5099/user/login \
  -H 'Content-Type: application/json' \
  -d '{"shortname":"dmart","password":"<your admin password>"}' \
  | jq -r '.records[0].attributes.access_token')

echo "$TOKEN"
```

Now hit the demo:

```bash
curl -s -H "Authorization: Bearer $TOKEN" \
  http://localhost:5240/dmart/spaces | jq .
```

---

## Endpoint walkthrough

| Verb | Path | Calls | Notes |
|---|---|---|---|
| `GET` | `/dmart/spaces` | `GetSpacesAsync(actor)` | Lists only spaces the actor has any access to. |
| `GET` | `/dmart/me` | `LoadUserMetaAsync(actor, actor)` | The caller's own user row. |
| `GET` | `/dmart/entry/{space}/{subpath}/{shortname}` | `LoadAsync(...)` | `subpath` uses `|` as path separator (e.g. `posts|2024` ⇒ `/posts/2024`). |
| `GET` | `/dmart/query/{space}/{subpath}?limit&offset` | `QueryAsync(...)` | Rows the actor can't see are silently filtered (matches dmart API). |
| `POST` | `/dmart/entry` | `SaveAsync(entry, actor)` | Upsert: gates as `create` or `update` depending on row existence. Body is a `DmartEntry` JSON. |
| `DELETE` | `/dmart/entry/{space}/{subpath}/{shortname}?type=` | `DeleteAsync(...)` | `type` defaults to `content`. `204` on success, `404` when missing, `403` when blocked. |
| `GET` | `/dmart/user/{shortname}` | `LoadUserMetaAsync(...)` | The actor must own the row or have `view` on it. |

### Sample calls

```bash
# Read your own user record
curl -s -H "Authorization: Bearer $TOKEN" \
  http://localhost:5240/dmart/me | jq .

# Paged query inside the management space
curl -s -H "Authorization: Bearer $TOKEN" \
  'http://localhost:5240/dmart/query/management/users?limit=5' | jq '.total, .records[].shortname'

# Permission-denied example (expect 403 + structured body)
curl -i -H "Authorization: Bearer $TOKEN" \
  http://localhost:5240/dmart/entry/some_locked_space/foo/bar

# Upsert a content entry
curl -i -X POST -H "Authorization: Bearer $TOKEN" \
     -H 'Content-Type: application/json' \
     http://localhost:5240/dmart/entry \
     -d '{
       "uuid": "11111111-1111-1111-1111-111111111111",
       "shortname": "demo_entry",
       "spaceName": "products",
       "subpath": "/catalog",
       "ownerShortname": "dmart",
       "resourceType": "content",
       "isActive": true
     }'
```

---

## What's intentionally simplified vs. dmart server

This demo is a thin SDK showcase, not a drop-in replacement for the dmart
HTTP layer. Compared to `csdmart`, the demo intentionally **omits**:

| Feature | Where it lives in csdmart | Why omitted here |
|---|---|---|
| Session row verification on each request | `csdmart/Auth/JwtBearerSetup.cs:77-120` | Couples auth to a live dmart Postgres session table; not needed to validate a JWT signature/issuer/audience. |
| `auth_token` cookie fallback | `csdmart/Auth/JwtBearerSetup.cs:62-69` | Header-only auth keeps the demo small. Add it back if your client sets the cookie. |
| Plugin dispatch (before/after hooks) | `csdmart/Plugins/**` | Adapter-only path bypasses plugins by design. |
| JSON Schema validation, workflow transitions | `csdmart/Services/SchemaValidator.cs`, `WorkflowEngine.cs` | The SDK doesn't validate — your write goes through to the DB if RBAC allows. |
| Token issuance | `csdmart/Auth/JwtIssuer.cs` | Use dmart's `/user/login` to mint tokens. |

The RBAC contract IS faithful: role → permission walks, ACL grants,
`query_policies` LIKE filters, and the `own`/`is_active` conditions all
match the server — see
[`Dmart.SqlAdapter/Permissions/PermissionEngine.cs`](DmartMDWDemo/Dmart.SqlAdapter/Permissions/PermissionEngine.cs).

---

## Further reading

- [`DmartMDWDemo/Dmart.SqlAdapter/README.md`](DmartMDWDemo/Dmart.SqlAdapter/README.md) —
  full SDK guide (configuration, DI patterns, RBAC enforcement,
  troubleshooting).
- [`DmartMDWDemo/Program.cs`](DmartMDWDemo/Program.cs) — every line of
  the integration; `DmartConfig` is at the bottom of the file.
