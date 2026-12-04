// Shared helpers for the k6 scenarios.
import http from 'k6/http';

export const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080';
export const DEVICES = `${BASE_URL}/api/v1/devices`;
const JSON_HEADERS = { 'Content-Type': 'application/json' };

// Domain answers (404/409/412) are expected outcomes, not transport failures.
export const expected = http.expectedStatuses({ min: 200, max: 299 }, 304, 404, 409, 412);

// Self-contained UUIDv4 generator so CI does not depend on external jslib.k6.io availability.
function uuidv4() {
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => {
    const r = (Math.random() * 16) | 0;
    return (c === 'x' ? r : (r & 0x3) | 0x8).toString(16);
  });
}

export function etagOf(res) {
  return res.headers.Etag || res.headers.etag || res.headers.ETag;
}

export function createDevice(name, brand, state = 'available') {
  const key = uuidv4();
  const body = JSON.stringify({ name, brand, state });
  const params = { headers: { ...JSON_HEADERS, 'Idempotency-Key': key }, tags: { name: 'POST /devices' }, responseCallback: expected };
  let res = http.post(DEVICES, body, params);
  // Safe to retry: the Idempotency-Key guarantees at most one device is created.
  if (res.status >= 500 || res.status === 0) {
    res = http.post(DEVICES, body, params);
  }
  return res;
}

export function put(id, payload, etag, tag = 'PUT /devices/{id}') {
  const headers = { ...JSON_HEADERS };
  if (etag) headers['If-Match'] = etag;
  return http.put(`${DEVICES}/${id}`, JSON.stringify(payload), { headers, tags: { name: tag }, responseCallback: expected });
}

export function patch(id, payload, etag, tag = 'PATCH /devices/{id}') {
  const headers = { ...JSON_HEADERS };
  if (etag) headers['If-Match'] = etag;
  return http.patch(`${DEVICES}/${id}`, JSON.stringify(payload), { headers, tags: { name: tag }, responseCallback: expected });
}

export function del(id, etag, tag = 'DELETE /devices/{id}') {
  const headers = {};
  if (etag) headers['If-Match'] = etag;
  return http.del(`${DEVICES}/${id}`, null, { headers, tags: { name: tag }, responseCallback: expected });
}

export function get(id) {
  return http.get(`${DEVICES}/${id}`, { tags: { name: 'GET /devices/{id}' }, responseCallback: expected });
}

export function history(id) {
  return http.get(`${DEVICES}/${id}/history`, { tags: { name: 'GET /devices/{id}/history' }, responseCallback: expected });
}

export function list(query) {
  return http.get(`${DEVICES}?${query}`, { tags: { name: 'GET /devices?filter' }, responseCallback: expected });
}

export function randomItem(items) {
  return items[Math.floor(Math.random() * items.length)];
}
