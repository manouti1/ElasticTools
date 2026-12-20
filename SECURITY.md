# Security Policy

## Supported versions

| Version | Supported |
| ------- | --------- |
| 1.x     | Yes       |
| < 1.0   | No        |

Fixes go out on the latest release. There are no backport branches, so an older major version
stops receiving security fixes as soon as the next one is published.

## Reporting a vulnerability

Open a private advisory rather than a public issue:
<https://github.com/manouti1/ElasticTools/security/advisories/new>

Use a public issue only for something that is already harmless to describe in the open, such as a
missing header in documentation. A minimal reproduction against a throwaway cluster helps most;
redact any credential you had to use to reach that cluster.

## What the library does for you

These are behaviours of the current release, not intentions.

- **Server certificate validation is on by default.** `AllowInsecureTls` and
  `TrustedCertificateFingerprints` are explicit opt-ins. Both register the callback on this
  client's `ConnectionSettings`, and constructing a wrapper with `AllowInsecureTls = true` leaves
  the process-wide `ServicePointManager.ServerCertificateValidationCallback` untouched, so a
  wrapper that skips validation does not change TLS behaviour for the rest of the application.
- **Request and response bodies are not buffered or logged by default.** NEST streams them away
  unless `EnableRequestTracing` is set.
- **Credentials do not appear in exception text.** The NEST debug view that the library embeds in
  its exception messages carries the request URI and the node URL it failed to reach, not the
  `Authorization` header, and not the document bodies.
- **A missing document is a `null` return, not an exception**, so callers are not pushed into
  string-matching an error message that carries debug output.

## What remains the caller's responsibility

1. **TLS opt-outs are a real downgrade.** `AllowInsecureTls = true` accepts any certificate, which
   makes the connection trivially interceptable. Prefer `TrustedCertificateFingerprints` for a
   self-signed cluster. Neither setting should appear in production configuration.
2. **`EnableRequestTracing` writes document bodies to the debug log.** If your documents hold
   personal data, enabling it turns your log sink into a copy of that data.
3. **Constructing a wrapper performs writes.** `new ELKWrapper<T>(...)` ensures the index and alias
   exist, so the configured identity needs create permissions and the constructor can throw when
   the cluster is unreachable. Give the account the least access the application actually needs.
4. **Queries are built by your code.** The callbacks passed to `ScrollSearchAsync` receive NEST's
   fluent descriptors and are used verbatim. Field names and index names that come from user input
   must be validated by the caller; this library does not interpret them.
5. **The upstream client is frozen.** NEST 7.17.5 is the last release of that line, so it receives
   no further security fixes. It also only product-checks against Elasticsearch 7.x. Moving to
   `Elastic.Clients.Elasticsearch` is the plan for the next major, and until then this dependency
   is the main reason to keep an eye on the advisory list.

## How this repository is checked

| Control | Where |
| ------- | ----- |
| Dependency updates for NuGet and Actions | `.github/dependabot.yml` |
| Restore fails on a high or critical advisory | `Directory.Build.props`, switched on by the CI restore |
| Actions pinned to commit SHAs | `.github/workflows/ci.yml`, `.github/workflows/codeql.yml` |
| Static analysis | `.github/workflows/codeql.yml` |
| Secret scanning and push protection | Repository settings |
