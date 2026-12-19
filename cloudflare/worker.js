// Only /api/* reaches this script (see run_worker_first in wrangler.jsonc). Everything else is a
// static asset, which Cloudflare serves without running the Worker, so it doesn't count towards
// the free plan's daily request limit.
const API_HOST = "botafelit.runasp.net";

export default {
  async fetch(request) {
    const url = new URL(request.url);
    url.hostname = API_HOST;
    return fetch(new Request(url, request));
  },
};
