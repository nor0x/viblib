<script lang="ts">
	import { settings } from '#lib/settings.svelte.js';

	let dialog = $state<HTMLDialogElement>();
	let busy = $state(false);

	async function toggle() {
		if (settings.nsfw) return apply(false);
		// Turning it on asks once; after that the choice is remembered in this browser.
		if (!settings.nsfwConfirmed) return dialog?.showModal();
		await apply(true);
	}

	async function apply(on: boolean) {
		busy = true;
		try {
			await settings.setNsfw(on);
		} finally {
			busy = false;
		}
	}

	async function confirm() {
		dialog?.close();
		await apply(true);
	}
</script>

<div class="nsfw">
	<button
		class="switch"
		role="switch"
		aria-checked={settings.nsfw}
		disabled={busy}
		onclick={toggle}
		aria-describedby="nsfw-note"
	>
		<span class="track" aria-hidden="true"><span class="thumb"></span></span>
		Show NSFW vibes
	</button>
	<span id="nsfw-note" class="note">{settings.nsfw ? 'NSFW vibes are shown and marked.' : 'Posts marked NSFW on Reddit are hidden.'}</span>
</div>

<dialog bind:this={dialog} aria-labelledby="nsfw-title" aria-describedby="nsfw-text">
	<h2 id="nsfw-title">Show NSFW vibes?</h2>
	<p id="nsfw-text">
		Some posts on r/BooksThatFeelLikeThis are marked NSFW: their images or descriptions may include
		nudity, violence or other mature themes. They're hidden by default.
	</p>
	<p>Only turn this on if you're 18 or older and it's okay to see this content where you are. You can turn it off again anytime.</p>
	<div class="actions">
		<!-- In a modal dialog, focusing the choice that changes nothing is the recommended default. -->
		<!-- svelte-ignore a11y_autofocus -->
		<button class="btn" onclick={() => dialog?.close()} autofocus>Keep hidden</button>
		<button class="btn primary" onclick={confirm}>I'm 18+, show them</button>
	</div>
</dialog>

<style>
	.nsfw {
		display: flex;
		flex-wrap: wrap;
		align-items: center;
		gap: 4px 12px;
		font-size: 13px;
	}
	.switch {
		display: inline-flex;
		align-items: center;
		gap: 8px;
		padding: 4px 0;
		border: 0;
		background: none;
		color: var(--ink);
		font: inherit;
		font-weight: 500;
		cursor: pointer;
	}
	.track {
		position: relative;
		width: 34px;
		height: 20px;
		border-radius: 999px;
		background: var(--line);
		transition: background 0.2s;
		flex: none;
	}
	.thumb {
		position: absolute;
		top: 2px;
		left: 2px;
		width: 16px;
		height: 16px;
		border-radius: 50%;
		background: var(--card);
		box-shadow: 0 1px 2px rgb(0 0 0 / 0.3);
		transition: translate 0.2s;
	}
	.switch[aria-checked='true'] .track {
		background: var(--accent);
	}
	.switch[aria-checked='true'] .thumb {
		translate: 14px 0;
	}
	.switch:focus-visible .track {
		outline: 2px solid var(--accent);
		outline-offset: 2px;
	}
	.note {
		color: var(--ink-3);
	}
	dialog {
		max-width: min(440px, calc(100vw - 32px));
		padding: 22px;
		border: 0;
		border-radius: var(--radius);
		background: var(--card);
		color: var(--ink);
		box-shadow: 0 20px 60px rgb(0 0 0 / 0.35);
	}
	dialog::backdrop {
		background: rgb(20 15 10 / 0.55);
		backdrop-filter: blur(2px);
	}
	dialog h2 {
		font-size: 22px;
		margin-bottom: 10px;
	}
	dialog p {
		margin: 0 0 10px;
		color: var(--ink-2);
		font-size: 14px;
		line-height: 1.55;
	}
	.actions {
		display: flex;
		flex-wrap: wrap;
		justify-content: flex-end;
		gap: 8px;
		margin-top: 16px;
	}
	@media (prefers-reduced-motion: reduce) {
		.track,
		.thumb {
			transition: none;
		}
	}
</style>
