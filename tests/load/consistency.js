// Concurrency invariants under contention: many clients fight over a handful of devices.
//
// Every client reads a device (state + ETag) and then acts on what it saw, using If-Match:
//   - seen in-use  -> try to rename, rebrand, release+rename, or delete => must ONLY get 409 or 412
//   - otherwise    -> toggle state                                      => 200, or 412 if someone was faster
// Teardown verifies all contended devices still exist and have contiguous state-history chains.
import { check } from 'k6';
import { Counter } from 'k6/metrics';
import { createDevice, del, etagOf, get, history, patch, randomItem } from './lib.js';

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
  if (seen.status >= 500) {
    serverErrors.add(1);
    return;
  }
  if (seen.status !== 200) {
    violations.add(1);
    return;
  }

  const etag = etagOf(seen);
  const inUse = seen.json('state') === 'in-use';

  let res;
  const roll = Math.random();
  if (inUse && roll < 0.25) {
    res = patch(id, { name: `renamed-${__VU}-${__ITER}` }, etag, 'rename in-use');
    if (res.status !== 409 && res.status !== 412) violations.add(1);
  } else if (inUse && roll < 0.45) {
    res = patch(id, { brand: `brand-${__VU}-${__ITER}` }, etag, 'rebrand in-use');
    if (res.status !== 409 && res.status !== 412) violations.add(1);
  } else if (inUse && roll < 0.60) {
    res = patch(id, { state: 'available', name: `sneaky-${__VU}-${__ITER}` }, etag, 'release-and-rename in-use');
    if (res.status !== 409 && res.status !== 412) violations.add(1);
  } else if (inUse && roll < 0.75) {
    res = del(id, etag, 'delete in-use');
    if (res.status !== 409 && res.status !== 412) violations.add(1);
  } else {
    res = patch(id, { state: inUse ? 'available' : 'in-use' }, etag, 'toggle state');
  }

  if (res.status >= 500) serverErrors.add(1);
  check(res, { 'no server error': (r) => r.status < 500 });
}

export function teardown(data) {
  for (const id of data.ids) {
    const dev = get(id);
    if (dev.status !== 200) violations.add(1);
    const h = history(id);
    if (h.status !== 200) {
      violations.add(1);
      continue;
    }
    const items = h.json();
    if (!Array.isArray(items) || items.length === 0 || items[0].fromState !== null) {
      violations.add(1);
      continue;
    }
    for (let i = 1; i < items.length; i++) {
      if (items[i].fromState !== items[i - 1].toState || items[i].fromState === items[i].toState) {
        violations.add(1);
      }
    }
  }
}
