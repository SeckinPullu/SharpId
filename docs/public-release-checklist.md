# Going public

Run these in order when moving the repository from private to public.

1. Confirm the latest `secret-scan` CI job on `main` is green across full history.
2. Confirm `README.md` and the configuration reference describe the current release.
3. Make the repository public: Settings > General > Danger Zone > Change visibility.
4. Make the image public: the GHCR package page > Package settings > Change visibility. This is separate from repository visibility.
5. On a machine with no GitHub login, run `docker pull` for the image to confirm anonymous access.
6. Turn on branch protection for `main`, requiring the CI jobs.
7. Remove the `docker login ghcr.io` step from the deployment docs.
