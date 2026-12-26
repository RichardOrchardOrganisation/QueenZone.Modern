/* global http, SMOKE_PORT, DELIVERY */
// Maestro executes this on the runner. The response has no body.
const armed = http.post('http://127.0.0.1:' + SMOKE_PORT + '/__smoke/session/arm', {
  headers: { 'X-QZ-Smoke': '1', 'X-QZ-Delivery': DELIVERY },
  body: ''
});
if (armed.status !== 204) throw new Error('Testing session setup failed');
