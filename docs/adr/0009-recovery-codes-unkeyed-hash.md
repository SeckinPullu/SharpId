# Store recovery codes as unkeyed SHA-256 hashes of 80 random bits

A recovery code is 10 random bytes, 80 bits, shown as 16 base32 characters. Nobody can guess 80 random bits from a hash of them, so a slow or keyed hash would add cost and no protection. An HMAC under a key derived from the master secret would not do either: the secret rotation job (Slice 12) recomputes blind indexes from plaintext, but the plain codes exist only in the user's hands, so a keyed hash could never be recomputed and every code would stop working at the first rotation. An unkeyed hash survives rotation untouched, as user tokens do.

## Consequences

- Recovery codes need no work in the secret rotation job.
- Anyone who reads the table can test a guess against all hashes at once; with 80 bits that guess is out of reach.
- The code stays at 80 bits. Shortening it or letting users choose their own codes would break the argument above and needs a new decision.
