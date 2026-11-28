# Send emails through an in-process queue instead of an outbox

A confirmation or reset email carries a plain user token, and only its hash may reach the database. A transactional outbox would store the email, link and token included, next to the user, and need its own table, pruning and a lease so one replica sends each row. We queue emails in memory instead: the request saves the token's hash, then writes the email to a `Channel` that a `BackgroundService` on the same replica sends through SMTP. A failed send is logged as a warning and dropped, without a retry.

## Consequences

- A plain token never reaches the database or the logs.
- An email still queued when the process crashes or stops is lost. The user asks for a new link, and the cooldown of one minute allows that soon.
- The queue holds at most 10,000 emails, so a flood of requests while the mail server is slow cannot exhaust memory. A new email that finds it full is dropped with a warning naming the user ID, and the request answers as usual.
- Delivery happens after the response, so an SMTP outage never fails or slows a request, and the answer to forgot password stays the same whether or not an email went out.
