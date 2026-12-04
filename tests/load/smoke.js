// Quick sanity check (CI): every endpoint answers correctly under light load.
import { check } from 'k6';
import { createDevice, get, list, patch } from './lib.js';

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
  check(fetched, { 'get 200': (r) => r.status === 200, 'etag present': (r) => !!r.headers.Etag });
  check(patch(id, { state: 'inactive' }, fetched.headers.Etag), { 'patch 200': (r) => r.status === 200 });
  check(list(`brand=${brand}&state=inactive`), { 'list 200': (r) => r.status === 200 });
}
