# ADR 0040: Everyone signs in; own users, LDAP and OIDC end in the same session

Status: accepted (issue #36)

Whoever reached the address could change and approve everything, and nobody knew
who had. With agents that push and merge this is no longer acceptable.

- **The API decides.** Every endpoint and the live connection need a session;
  exceptions say so themselves, and a test lists them. There is no switch to turn
  this off.
- **Three proofs, one session.** Name and password of an own user, name and
  password checked by LDAP, or the ID token of an OIDC provider. Each gives a
  random token of which only the hash is stored. So signing out, disabling a user
  and changing a password take effect at once.
- **The UI** keeps the token in its encrypted, HttpOnly cookie and sends it with
  each request. The menu shows who is signed in.
- **First administrator.** As long as there is none, the API writes a setup code
  into its log; only who runs the server can use it.
- **Two roles:** member and administrator (manages users). For LDAP and OIDC a
  group decides, and names are managed there.
- Passwords: at least 12 characters, hashed by ASP.NET Core Identity. Five wrong
  ones in a row lock an own user for 15 minutes.
- The name in the header leads to the own settings (name, password,
  two-factor sign-in); the menu beside it to colours and language, to the API
  keys, to the users, for administrators, and to log out (issues #110, #130). Second factor: ADR 0064.
- An answer in a run carries the name of the person.

## Configuration (API; `Oidc` also for the UI)

| Setting | Meaning |
|---|---|
| `Authentication:Standard` | own users, on by default |
| `Authentication:SessionHours` | 12 |
| `Authentication:Ldap:Host`, `Port`, `Security` | `Ldaps` (636), `StartTls` (389) or `None` for tests |
| `Authentication:Ldap:BindDn`, `BindPasswordEnvVar` | account that searches; the password by the name of its variable |
| `Authentication:Ldap:SearchBase`, `UserFilter` | Active Directory: `(&(objectClass=user)(sAMAccountName={0}))` |
| `Authentication:Ldap:RequiredGroup`, `AdminGroup` | distinguished names |
| `Authentication:Oidc:Authority`, `ClientId` | redirect address: `<UI>/signin-oidc` |
| `Authentication:Oidc:ClientSecretEnvVar` | UI only, name of the variable |
| `Authentication:Oidc:GroupClaim`, `RequiredGroup`, `AdminGroup` | |

## Consequences

- Programs that call the API sign in at `POST /api/auth/sign-in` and send the token.
- Behind a public address the UI needs HTTPS in front of it.
- Groups inside groups are not followed in LDAP.
