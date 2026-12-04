# 8. Per-instance rate limiting

Date: 2026-12-04 · Status: Accepted

## Context

The API must protect itself from a single noisy client. A precise global limit needs shared state (Redis or the
gateway); that is another moving part for a challenge-sized service.

## Decision

- ASP.NET Core's rate limiter, fixed window per client IP and per replica (`Traffic:RateLimitPermits` per
  `Traffic:RateLimitWindow`, default 300 per 10 s). Exceeding it returns 429 with `Retry-After`.
- The client IP comes from `X-Forwarded-For` only when `Traffic:TrustForwardedHeaders=true` and the proxy is on a
  private network, so clients cannot spoof it.

## Consequences

- The effective limit is `permits x replicas` behind a round-robin balancer. This is documented and acceptable as
  abuse protection, not as a billing quota.
- Moving the limit to the gateway or a distributed store is on the roadmap.
