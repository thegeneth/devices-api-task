# Service level objectives

| SLI | Measurement | Objective | Window |
|-----|-------------|-----------|--------|
| Availability | Share of requests not answered with 5xx (`http.server.request.duration` count by status) | 99.9% | 30 days |
| Latency | Share of requests completed in under 250 ms | 95% | 30 days |

Client errors (4xx) do not consume the error budget: they are the API enforcing its contract (validation, domain
rules, preconditions, rate limits).

## Error budget

99.9% over 30 days allows about 43 minutes of full outage, or 0.1% of requests failing.

| Alert | Condition | Meaning | Action |
|-------|-----------|---------|--------|
| `DevicesApiErrorBudgetFastBurn` | 5xx ratio > 14.4 x 0.1% over 5 min **and** 1 h | 2% of the monthly budget in 1 hour | Page |
| `DevicesApiHighLatency` | p95 > 250 ms for 10 min | Latency objective at risk | Ticket |
| `DevicesApiNoTraffic` | No request metrics for 10 min | API or telemetry down | Ticket |

The two-window condition (Google SRE workbook, "multiwindow, multi-burn-rate alerts") pages quickly on real
incidents and stops paging soon after recovery, without firing on short blips.

## Budget policy

- Budget left: ship normally.
- Budget exhausted: only reliability fixes and rollbacks ship until the 30-day ratio recovers.
- Every page gets a short postmortem ([template](postmortem-template.md)).
