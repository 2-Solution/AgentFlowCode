# 0064 Two-factor sign-in for own users

Status: accepted
Date: 2027-01-02
Extends: 0040 (issue #111)

## Context

Who signs in can release to production and enter credentials. A password alone can be guessed,
reused or read over a shoulder.

## Decision

- **TOTP** (RFC 6238: SHA-1, six digits, 30 seconds). Every authenticator app knows it, and it needs
  neither mail nor SMS nor a service outside.
- **Each person decides** in the own settings. Turning it on needs the password and a number of the
  app; until that number is confirmed nothing changes. Other sessions then end.
- **Two steps.** The right password gives no session but a proof that lasts five minutes and stops
  working when the password or the key changes. Session and number come after it.
- **A number works once**, one step early or late. Wrong numbers count like wrong passwords: five in
  a row lock the user for 15 minutes. The right password in between does not set the count back.
- **Ten codes for an emergency**, shown once, each good for one sign-in; only hashes are kept. An
  administrator can turn it off for somebody who lost the device as well.
- The key is stored encrypted (ASP.NET Core Data Protection). It is shown only while it is set up
  and never reaches the log or an AI; the picture is drawn on the server (QRCoder, MIT).
- **Not for LDAP and OIDC:** there the directory or provider asks for a second factor.

## Consequences

- Who loses the Data Protection keys of the API loses the keys of the apps: the codes for an
  emergency still work, and an administrator can turn two-factor sign-in off.
- Programs that sign in with name and password get `challenge` instead of a token and go on at
  `POST /api/auth/sign-in/two-factor`. Access keys (ADR 0052) are not asked for a number: they are
  long, limited, and can be revoked one by one.
- It is not possible yet to require it of everybody, and passkeys are not offered.
