# SharpId

A standalone OpenID Connect server that applications use for sign-in instead of building their own identity system.

## Language

**Deployment**:
One running SharpId installation with its own database and user pool.
_Avoid_: Tenant, instance

**User**:
A person who signs in through SharpId.
_Avoid_: Account, member

**Client**:
An application known to SharpId that requests tokens.
_Avoid_: App, relying party

**Metadata client**:
A client that nobody registered: its `client_id` is the URL of a document that describes it, which SharpId fetches from an allowed host and stores.
_Avoid_: Dynamic client, CIMD client, URL client

**Client metadata document**:
The JSON document at a metadata client's `client_id`, holding its name and redirect URIs.
_Avoid_: Client manifest, registration document

**Admin client**:
The built-in `sharpid-admin` client, which manages a deployment through the Admin API.
_Avoid_: Admin user, superuser

**Resource**:
An API that access tokens are for, as a name or a URL; scopes list resources, and a token carries them in `aud`.
_Avoid_: Audience, API identifier, target

**Bound resource**:
The one resource a client named when it asked for authorization, which every token of that grant is for.
_Avoid_: Requested audience, resource indicator

**User-only scope**:
A scope only a user can grant, so a client acting for itself cannot request it.
_Avoid_: Delegated scope, user scope

**Declared client**:
A client listed in the bootstrap configuration, created on start when missing and left as it is when present.
_Avoid_: Seeded client, static client

**Role**:
A named permission a user holds, listed in access tokens under the `role` claim; its name never changes.
_Avoid_: Group, permission, claim

**Security stamp**:
A random value each user holds and each session carries; setting a password and turning MFA on or off renew it, which ends the user's other sessions.
_Avoid_: Session version, concurrency stamp

**User token**:
A single-use, expiring token sent to a user in a link, stored only as a hash: an email confirmation or a password reset.
_Avoid_: Code, OTP, magic link

**Email confirmation**:
Proof that a user controls their email address, given by using the link of a confirmation email or of a password reset.
_Avoid_: Email verification, activation

**Lockout**:
A time during which a user cannot sign in, started by too many wrong passwords or MFA codes and stored on the user; sign-in answers as for a wrong password.
_Avoid_: Ban, block, suspension

**MFA challenge**:
The step after a right password where a user with MFA enters a code from their authenticator or a recovery code before a session starts.
_Avoid_: Second step, 2FA prompt

**Recovery code**:
A single-use code that replaces an authenticator code, shown once when MFA is turned on or new codes are made, and stored only as a hash.
_Avoid_: Backup code, reset code

**Personal data**:
User values encrypted at rest, such as email and phone.
_Avoid_: PII, sensitive fields

**Master secret**:
The configured root value that all encryption and blind index keys derive from.
_Avoid_: Encryption key, password

**Secret rotation**:
Replacing the master secret: the old value moves to the previous secrets, which still decrypt and find records, while a background job re-encrypts every record with the new one.
_Avoid_: Key rotation, re-keying

**Server key**:
A signing or encryption key the OpenID Connect server keeps in the database, encrypted with the master secret.
_Avoid_: Certificate, JWK

**Blind index**:
A keyed hash of a personal data value that allows exact-match lookup without decryption.
_Avoid_: Email hash, search hash

**Lease**:
A time-limited database record that lets one replica run a background job.
_Avoid_: Distributed lock

**Slice**:
A vertical unit of delivery that maps to one GitHub issue and one PR.
_Avoid_: Phase, milestone
