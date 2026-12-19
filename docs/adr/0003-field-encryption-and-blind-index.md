# Field encryption with a blind index, applied by EF value converters

Personal data is encrypted with AES-256-GCM and a random nonce, so equal values produce different ciphertexts and cannot be queried. A separate HMAC-SHA256 blind index column provides lookup. EF value converters apply the encryption in Persistence rather than services doing it by hand, because a single forgotten call in a service would write plaintext.

## Consequences

- Personal data supports exact-match lookup only; partial search such as `LIKE` is impossible.
- Losing the master secret makes the data unrecoverable.
- Rotating the secret requires recomputing blind indexes, so lookups check the indexes of every configured secret until the old secret is removed.
