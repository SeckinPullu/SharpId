# Registration tells whether an email is taken

Login keeps account existence hidden, but registration does not. Hiding it during registration would need a "check your inbox" flow for every attempt, which is impossible without email and confusing for users who mistype their address. So `POST /account/validate-email` answers whether an address is free, the form shows a tick or a cross, and `POST /account/register` reports a taken address as an error.

## Consequences

- Anyone can learn whether an address is registered, including for inactive users, since the address stays unique. The IP rate limit in Slice 10 covers `validate-email` and `register` to slow enumeration.
- Login still answers "Invalid email or password" for unknown, wrong and inactive alike, so the endpoint that reveals a valid password never reveals existence.
- The availability answer is a hint. The register endpoint checks again and the unique blind index settles concurrent registrations, so there is no reservation or lock.
