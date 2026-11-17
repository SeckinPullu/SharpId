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
An application registered with SharpId that requests tokens.
_Avoid_: App, relying party

**Admin client**:
The built-in `sharpid-admin` client, which manages a deployment through the Admin API.
_Avoid_: Admin user, superuser

**Declared client**:
A client listed in the bootstrap configuration, created on start when missing and left as it is when present.
_Avoid_: Seeded client, static client

**Role**:
A named permission a user holds, listed in access tokens under the `role` claim; its name never changes.
_Avoid_: Group, permission, claim

**Personal data**:
User values encrypted at rest, such as email and phone.
_Avoid_: PII, sensitive fields

**Master secret**:
The configured root value that all encryption and blind index keys derive from.
_Avoid_: Encryption key, password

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
