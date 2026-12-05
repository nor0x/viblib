import { invalidateAll } from '$app/navigation';

// Prefixed from before the VibLib rename; kept so saved preferences carry over.
const NSFW_KEY = 'vibeshelf:nsfw';
const CONFIRMED_KEY = 'vibeshelf:nsfw-confirmed';
const THEME_KEY = 'vibeshelf:theme';

export type Theme = 'light' | 'dark';

function load(key: string) {
	try {
		return typeof localStorage !== 'undefined' ? localStorage.getItem(key) : null;
	} catch {
		return null; // storage blocked (private mode, strict settings): just don't remember
	}
}

function save(key: string, value: string) {
	try {
		localStorage.setItem(key, value);
	} catch {
		// see load()
	}
}

function read(key: string) {
	return load(key) === '1';
}

function write(key: string, value: boolean) {
	save(key, value ? '1' : '0');
}

/** app.html sets this before first paint, from the saved choice or the system setting. */
function shownTheme(): Theme {
	return typeof document !== 'undefined' && document.documentElement.dataset.theme === 'dark'
		? 'dark'
		: 'light';
}

function show(theme: Theme) {
	document.documentElement.dataset.theme = theme;
}

/** Viewer preferences, kept in this browser. */
class Settings {
	/** Include vibes the subreddit marked NSFW. Off by default. */
	nsfw = $state(read(NSFW_KEY));
	/** Whether the viewer has confirmed the NSFW warning once; later toggles don't ask again. */
	nsfwConfirmed = $state(read(CONFIRMED_KEY));
	/** Light or dark. Follows the system setting until the viewer picks one. */
	theme = $state<Theme>(shownTheme());

	setTheme(theme: Theme) {
		this.theme = theme;
		save(THEME_KEY, theme);
		show(theme);
	}

	async setNsfw(on: boolean) {
		if (on) {
			this.nsfwConfirmed = true;
			write(CONFIRMED_KEY, true);
		}
		this.nsfw = on;
		write(NSFW_KEY, on);
		// Every page's data comes through the API client, which reads this setting: reload it all.
		await invalidateAll();
	}
}

export const settings = new Settings();

// Without a choice of their own, follow the system when it switches (e.g. at sunset).
if (typeof window !== 'undefined') {
	matchMedia('(prefers-color-scheme: dark)').addEventListener('change', (e) => {
		if (load(THEME_KEY)) return;
		settings.theme = e.matches ? 'dark' : 'light';
		show(settings.theme);
	});
}
