# Track secret rotation in a state row and restart replicas together

Rotating the master secret means rewriting every encrypted value with the new key. Entities hold plaintext once their value converters ran, so no query can select the rows still encrypted with the old key, and raw SQL that reads the key id from the ciphertext is ruled out for writes. The job therefore walks every encrypted entity type in key order and rewrites each row, and a single `SecretRotations` row records the target key id and a keyset cursor of entity type and last key. Each batch moves the cursor in the same save, so a failed or interrupted run resumes where it stopped instead of starting over.

Completing a rotation also records the key ids configured at that moment. A completed row for the current key is therefore not enough to skip a run: a configured previous key it does not cover may have written records, as when the secrets are swapped back before the job ran with the new one, so the job scans again. Removing the old secret after a finished rotation leaves only covered keys and starts nothing.

The rewrite goes through `IEncryptedDataRepository`, which does not derive from `IRepository<T>`: it spans every encrypted entity type, where finding, adding or removing one entity has no meaning. Rewritten rows keep their `UpdatedAt`, since a new ciphertext of the same value is no update; the repository marks the rows it rewrites so the timestamp interceptor skips them, rather than guessing from which columns changed, since a real email change looks the same.

Lookups do not consult that row. They match the blind index of every configured secret for as long as `Encryption__PreviousSecrets` is set, so a request never depends on how far the job has come. The row serves the job and the startup check, which stops a replica whose secrets cannot read the stored data.

Replicas are not coordinated during a rolling update. A replica that still runs with the old configuration does not know the new key, so it cannot read records that new replicas or the job wrote with it. Operators restart all replicas together instead.

## Consequences

- An encrypted entity type needs a single Guid key; a model with any other key fails the scan.
- Every row is rewritten once per rotation, whether or not it already used the new key. A user's `Version` changes like any write, so a concurrent sign-in conflicts and the batch is read again; `UpdatedAt` stays.
- Removing the old secret before the job reports completion, or configuring a secret the data was not encrypted with, stops startup instead of failing requests later.
- A rotation is aborted by swapping the secrets back, which rewrites everything with the old key, even when the job never ran with the new one.
