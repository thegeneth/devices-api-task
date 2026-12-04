// Quick sanity check (CI): every endpoint answers correctly under light load.
import { check } from 'k6';
import { createDevice, del, etagOf, get, history, list, patch, put } from './lib.js';

export const options = {
  vus: 5,
  duration: '15s',
  thresholds: {
    checks: ['rate==1.0'],
    http_req_failed: ['rate<0.01'],
    http_req_duration: ['p(95)<300'],
  },
};

export default function () {
  const brand = `smoke-${__VU}`;
  const created = createDevice(`device-${__ITER}`, brand);
  check(created, { 'create 201': (r) => r.status === 201 });
  const id = created.json('id');

  const fetched = get(id);
  const etag1 = etagOf(fetched);
  check(fetched, { 'get 200': (r) => r.status === 200, 'etag present': () => !!etag1 });

  const patched = patch(id, { state: 'inactive' }, etag1);
  const etag2 = etagOf(patched);
  check(patched, { 'patch 200': (r) => r.status === 200, 'patch updates etag': () => !!etag2 && etag2 !== etag1 });

  const replaced = put(id, { name: `device-${__ITER}-v2`, brand, state: 'available' }, etag2);
  const etag3 = etagOf(replaced);
  check(replaced, { 'put 200': (r) => r.status === 200, 'put updates etag': () => !!etag3 && etag3 !== etag2 });

  const transitions = history(id);
  check(transitions, {
    'history 200': (r) => r.status === 200,
    'history records transitions': (r) => Array.isArray(r.json()) && r.json().length === 3,
  });

  check(list(`brand=${brand}&state=available`), { 'list 200': (r) => r.status === 200 });
  check(del(id, etag3), { 'delete 204': (r) => r.status === 204 });
}
