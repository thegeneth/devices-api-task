// Concurrency invariants under contention: many clients fight over a handful of devices.
//
// Every client reads a device (state + ETag) and then acts on what it saw, using If-Match:
//   - seen in-use  -> try to rename it        => must NEVER succeed (409 rule or 412 stale)
//   - seen in-use  -> try to delete it        => must NEVER succeed (409 or 412)
//   - otherwise    -> toggle state / rename   => 200, or 412 if someone was faster
// Any 2xx on a forbidden operation or any 5xx is a violation and fails the run.
import http from 'k6/http';
import { check } from 'k6';
import { Counter } from 'k6/metrics';
import { DEVICES, createDevice, get, patch, randomItem, expected } from './lib.js';

const violations = new Counter('rule_violations');
const serverErrors = new Counter('server_errors');

export const options = {
  scenarios: {
    contention: { executor: 'constant-vus', vus: Number(__ENV.VUS || 50), duration: __ENV.DURATION || '30s' },
  },
  thresholds: {
    rule_violations: ['count==0'],
    server_errors: ['count==0'],
  },
};

export function setup() {
  const ids = [];
  for (let i = 0; i < 5; i++) ids.push(createDevice(`contended-${i}`, 'Contention', 'available').json('id'));
  return { ids };
}

export default function (data) {
  const id = randomItem(data.ids);
  const seen = get(id);
  if (seen.status !== 200) return;
  const etag = seen.headers.Etag;
  const inUse = seen.json('state') === 'in-use';

  let res;
  if (inUse && Math.random() < 0.4) {
    res = patch(id, { name: `renamed-${__VU}-${__ITER}` }, etag, 'rename in-use');
    if (res.status >= 200 && res.status < 300) violations.add(1);
  } else if (inUse && Math.random() < 0.2) {
    res = http.del(`${DEVICES}/${id}`, null, { headers: { 'If-Match': etag }, tags: { name: 'delete in-use' }, responseCallback: expected });
    if (res.status >= 200 && res.status < 300) violations.add(1);
  } else {
    res = patch(id, { state: inUse ? 'available' : 'in-use' }, etag, 'toggle state');
  }

  if (res.status >= 500) serverErrors.add(1);
  check(res, { 'no server error': (r) => r.status < 500 });
}
