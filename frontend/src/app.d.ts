// See https://svelte.dev/docs/kit/types#app.d.ts
// for information about these interfaces
declare global {
	namespace App {
		// interface Error {}
		// interface Locals {}
		// interface PageData {}
		// interface PageState {}
		// interface Platform {}
	}

	interface Window {
		// GoatCounter's count.js, loaded async from app.html; absent until it arrives or if blocked.
		goatcounter?: { count(vars?: { path?: string; title?: string; event?: boolean }): void };
	}
}

export {};
