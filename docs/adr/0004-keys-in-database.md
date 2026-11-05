# Signing and Data Protection keys live in the database

Containers are disposable and replicas must agree on keys, or sessions drop and tokens stop validating on every restart. The usual answer, a mounted certificate or volume, conflicts with the goal of running from configuration alone. Keys are therefore generated on first start, encrypted with the master secret and stored in the database. A mounted certificate remains an option for operators who need it.
