<script lang="ts">
	export interface BarRow {
		label: string;
		/** Secondary text after the label, e.g. the author. */
		sub?: string | null;
		value: number;
		href?: string;
	}

	let { rows, unit }: { rows: BarRow[]; unit: string } = $props();

	const max = $derived(Math.max(1, ...rows.map((r) => r.value)));
</script>

<!-- Every value is printed at its bar's tip, so the list needs no axis or tooltip. -->
<ol class="bars">
	{#each rows as row (row.label + (row.sub ?? ''))}
		<li>
			<svelte:element this={row.href ? 'a' : 'div'} class="row" href={row.href}>
				<span class="name">
					{row.label}{#if row.sub}<span class="sub">{` · ${row.sub}`}</span>{/if}
				</span>
				<span class="track">
					<span class="bar" style:width="calc((100% - 48px) * {row.value / max})"></span>
					<span class="value">{row.value.toLocaleString()}<span class="sr"> {unit}</span></span>
				</span>
			</svelte:element>
		</li>
	{/each}
</ol>

<style>
	.bars {
		list-style: none;
		margin: 0;
		padding: 0;
		display: grid;
		/* minmax(0, …) lets long titles shrink to an ellipsis instead of widening the page. */
		grid-template-columns: minmax(0, 1fr);
		gap: 2px;
	}
	.row {
		display: block;
		padding: 5px 8px;
		margin: 0 -8px;
		border-radius: 8px;
		text-decoration: none;
	}
	a.row:hover,
	a.row:focus-visible {
		background: var(--paper-2);
	}
	a.row:hover .bar {
		filter: brightness(1.15);
	}
	.name {
		display: block;
		overflow: hidden;
		text-overflow: ellipsis;
		white-space: nowrap;
		font-size: 14px;
		font-weight: 500;
	}
	.sub {
		color: var(--ink-2);
		font-weight: 400;
	}
	.track {
		display: flex;
		align-items: center;
		gap: 8px;
		margin-top: 3px;
	}
	/* Bars scale to the track minus room for the value at the tip of the longest one. */
	.bar {
		flex: none;
		min-width: 2px;
		height: 10px;
		border-radius: 0 4px 4px 0;
		background: var(--accent);
	}
	.value {
		font-size: 12px;
		font-weight: 600;
		color: var(--ink-2);
		font-variant-numeric: tabular-nums;
	}
	.sr {
		position: absolute;
		width: 1px;
		height: 1px;
		overflow: hidden;
		clip-path: inset(50%);
	}
</style>
