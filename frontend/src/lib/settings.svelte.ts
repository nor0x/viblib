import { invalidateAll } from '$app/navigation';

const NSFW_KEY = 'vibeshelf:nsfw';
const CONFIRMED_KEY = 'vibeshelf:nsfw-confirmed';

function read(key: string) {
	try {
		return typeof localStorage !== 'undefined' && localStorage.getItem(key) === '1';
	} catch {
		return false; // storage blocked (private mode, strict settings): just don't remember
	}
}

function write(key: string, value: boolean) {
	try {
		localStorage.setItem(key, value ? '1' : '0');
	} catch {
		// see read()
	}
}

/** Viewer preferences, kept in this browser. */
class Settings {
	/** Include vibes the subreddit marked NSFW. Off by default. */
	nsfw = $state(read(NSFW_KEY));
	/** Whether the viewer has confirmed the NSFW warning once; later toggles don't ask again. */
	nsfwConfirmed = $state(read(CONFIRMED_KEY));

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
