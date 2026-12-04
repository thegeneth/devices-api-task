// Mixed read/write workload at a constant arrival rate, with latency and error budgets.
//   RATE (req/s, default 200), DURATION (default 1m)
import { check } from 'k6';
import { createDevice, get, list, patch, randomItem } from './lib.js';

const BRANDS = ['Apple', 'Samsung', 'Google', 'Lenovo', 'Dell', 'HP', 'Xiaomi', 'Sony'];
const STATES = ['available', 'in-use', 'inactive'];

export const options = {
  scenarios: {
    mixed: {
      executor: 'constant-arrival-rate',
      rate: Number(__ENV.RATE || 200),
      timeUnit: '1s',
      duration: __ENV.DURATION || '1m',
      preAllocatedVUs: 50,
      maxVUs: 400,
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'],
    'http_req_duration{name:GET /devices/{id}}': ['p(95)<100'],
    'http_req_duration{name:GET /devices?filter}': ['p(95)<150'],
    'http_req_duration{name:POST /devices}': ['p(95)<200'],
    'http_req_duration{name:PATCH /devices/{id}}': ['p(95)<200'],
  },
};

export function setup() {
  const ids = [];
  for (let i = 0; i < 500; i++) {
    const res = createDevice(`seed-${i}`, randomItem(BRANDS), randomItem(STATES));
    if (res.status === 201) ids.push(res.json('id'));
  }
  return { ids };
}

export default function (data) {
  const roll = Math.random();
  if (roll < 0.45) {
    check(list(`brand=${randomItem(BRANDS)}&pageSize=20`), { 'list ok': (r) => r.status === 200 });
  } else if (roll < 0.6) {
    check(list(`state=${randomItem(STATES)}&pageSize=20`), { 'list ok': (r) => r.status === 200 });
  } else if (roll < 0.8) {
    check(get(randomItem(data.ids)), { 'get ok': (r) => r.status === 200 || r.status === 404 });
  } else if (roll < 0.9) {
    check(createDevice(`load-${__VU}-${__ITER}`, randomItem(BRANDS)), { 'create ok': (r) => r.status === 201 });
  } else {
    const res = patch(randomItem(data.ids), { state: randomItem(STATES) });
    check(res, { 'patch ok': (r) => [200, 404, 409].includes(r.status) });
  }
}
