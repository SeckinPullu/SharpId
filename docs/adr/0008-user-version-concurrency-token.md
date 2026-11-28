# Guard users with a version token and retry sign-in writes

Lockout counts wrong passwords on the user. Two failures arriving together, on one replica or two, read the same count and would each save it plus one, so one failure would be lost. An atomic `UPDATE ... SET AccessFailedCount = AccessFailedCount + 1` needs `ExecuteUpdate` or raw SQL, which the design rules out for writes. `User` therefore gets a `Version` concurrency token like `JobLease`'s: a Guid, which behaves the same on PostgreSQL and SQL Server, renewed by a save interceptor whenever the user's row changes, so no Domain method can forget it. Changes to tokens and roles touch other tables and leave it alone.

A save based on an outdated read fails with `ConcurrencyConflictException`. Sign-in writes read the user again and apply their change once more. Counting a failure retries up to `Lockout__MaxFailedAttempts` times: every conflict is another writer's progress, so within that many the count reaches the limit, and a reread that finds a lockout or an inactive user stops at once. Clearing the count or upgrading the hash after the right password retries up to 3 times. The reread decides again: a renewed security stamp, a deactivation, a lockout or a deleted user voids a sign-in whose password was checked before.

## Consequences

- Parallel failures all count. Requests already past the lockout check are still verified, so concurrency can let a few guesses more than the limit through; the per-IP rate limit bounds that.
- When the retries run out, the sign-in answers "Invalid email or password." and logs a warning with the user ID. An error only for existing accounts would tell them apart.
- Every other write to a user, from the Admin API or an account flow, now fails when a sign-in changed the user since it was read. The Admin API answers 409 as for any concurrency conflict, and the account flows keep their current error path.
