import { getAppConfig } from '../config';

let sequence = 0;

function smokeRoute(url: string) {
  const path = url.split('?')[0];
  if (path.endsWith('/content/news')) return 'news-list';
  return /\/content\/news\/\d+$/.test(path) ? 'news-story' : 'content';
}

// Limit traces to a smoke embed calling the deterministic Testing host.
// Keep route values, query strings, bodies and exception messages out of logs.
export function beginSmokeRead(method: string, url: string) {
  if (method !== 'GET' || !/^http:\/\/(?:127\.0\.0\.1|10\.0\.2\.2):5098\/api\/v1\/content\//.test(url)) {
    return null;
  }
  const config = getAppConfig();
  if (config.appEnv !== 'development' || config.smokeEmbed !== true) return null;

  const started = Date.now();
  const id = `qz-${started}-${++sequence}`;
  const route = smokeRoute(url);
  console.info(`smoke_client id=${id} route=${route} phase=start`);
  return {
    id,
    finish(state: 'completed' | 'timeout' | 'cancelled' | 'fault', status: number) {
      const elapsed = Math.max(0, Date.now() - started);
      console.info(`smoke_client id=${id} route=${route} phase=${state} status=${status} elapsedMs=${elapsed}`);
    },
  };
}
