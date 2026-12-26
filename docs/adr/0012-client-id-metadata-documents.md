# Implement client ID metadata documents in SharpId, for allowed hosts only

AI clients such as Claude connect to MCP servers their vendor has never heard of, so nobody registers them at each identity provider by hand. They identify themselves with an https URL as `client_id`, and the server reads their name and redirect URIs from the JSON document there (draft-ietf-oauth-client-id-metadata-document-03). OpenIddict 7 has no support for it, so SharpId fetches and validates the documents itself, before OpenIddict looks the client up. Dynamic Client Registration, the older alternative, would let anonymous callers create unlimited clients that nobody can tell apart or trace to a host.

The draft lets a server accept any URL. SharpId accepts only hosts the operator lists, and the feature is off by default. The `client_id` comes from anonymous requests, so an open server would fetch any URL a stranger names and show users consent pages for any app that calls itself anything. An operator knows which AI clients their users need, and there are few of them. The address check on every connection stays in place on top of the list, because a listed name can still resolve to an internal address.

A validated client becomes an ordinary OpenIddict application with its validation time in `Properties`. The code flow, consents, tokens, the Admin API and deletion then work as for every other client, without a second client model or a migration. What the operator decides, the switch, the hosts and the scopes, is not stored with the client but read from the configuration on every request, so a changed setting applies to stored clients at once.

When the client's host fails temporarily, the stored copy keeps serving for up to 24 hours after its last validation. Otherwise a short outage of a host SharpId does not control would sign out every user of that client. A host that answers with something invalid is different: it says that the client changed or is gone, so the client stops at once.

## Consequences

- SharpId tracks a draft. A changed rule in a later version needs a change here, and OpenIddict's own support, once it exists, could replace this code.
- A new AI client needs a configuration change and a restart before its users can sign in.
- A client removed or taken over at its host keeps working for as long as its copy is fresh, at most 24 hours. Removing the host from the list stops it with the restart.
- SharpId needs outbound HTTPS without a proxy, since a proxy would hide the address the check depends on.
- Anyone can name a client whose redirect URIs are all on the user's own computer, and no server can tell which program listens there. The consent page warns about it instead of refusing, since command line clients work that way.
