<script lang="ts">
	export interface Column {
		/** Full name for the tooltip and table, e.g. "March 2026". */
		label: string;
		/** Short axis label, shown when there's room. */
		tick: string;
		value: number;
	}

	let { columns, unit, title }: { columns: Column[]; unit: string; title: string } = $props();

	let width = $state(0);
	let active = $state<number | null>(null);

	const max = $derived(Math.max(1, ...columns.map((c) => c.value)));
	// Gridlines at round numbers: 1, 2 or 5 times a power of ten, three or four of them.
	const step = $derived.by(() => {
		const rough = max / 3;
		const power = 10 ** Math.floor(Math.log10(rough));
		return [1, 2, 5, 10].map((m) => m * power).find((s) => s >= rough) ?? power * 10;
	});
	const top = $derived(Math.ceil(max / step) * step);
	const ticks = $derived(Array.from({ length: Math.round(top / step) + 1 }, (_, i) => i * step));
	const peak = $derived(columns.findIndex((c) => c.value === max));
	// Label every nth column so axis labels never collide (about 56px each).
	const every = $derived(Math.max(1, Math.ceil((columns.length * 56) / Math.max(width, 1))));

	function compact(n: number) {
		if (n >= 1_000_000) return `${+(n / 1_000_000).toFixed(1)}M`;
		return n >= 1000 ? `${+(n / 1000).toFixed(1)}K` : `${n}`;
	}
</script>

<figure class="chart">
	<div class="plot" role="group" aria-label={title} bind:clientWidth={width} onpointerleave={() => (active = null)}>
		{#each ticks as t (t)}
			<div class="grid" style:bottom="{(t / top) * 100}%"><span>{compact(t)}</span></div>
		{/each}
		<div class="columns">
			{#each columns as c, i (c.label)}
				<!-- A button so the value shows on keyboard focus and on tap, not only on hover. -->
				<button
					type="button"
					class="slot"
					class:active={active === i}
					aria-label="{c.label}: {c.value.toLocaleString()} {unit}"
					onpointerenter={() => (active = i)}
					onclick={() => (active = i)}
					onfocus={() => (active = i)}
					onblur={() => (active = null)}
				>
					<span class="bar" style:height="{(c.value / top) * 100}%">
						{#if i === peak}<span class="cap">{c.value.toLocaleString()}</span>{/if}
					</span>
					{#if active === i}
						<span class="tip" class:left={i > columns.length / 2}>
							<strong>{c.value.toLocaleString()}</strong>
							<span>{unit} · {c.label}</span>
						</span>
					{/if}
				</button>
			{/each}
		</div>
	</div>
	<div class="axis" aria-hidden="true">
		{#each columns as c, i (c.label)}
			<span>{i % every === 0 ? c.tick : ''}</span>
		{/each}
	</div>
	<details>
		<summary>Show as a table</summary>
		<table>
			<thead><tr><th scope="col">{title}</th><th scope="col">{unit}</th></tr></thead>
			<tbody>
				{#each columns as c (c.label)}
					<tr><td>{c.label}</td><td>{c.value.toLocaleString()}</td></tr>
				{/each}
			</tbody>
		</table>
	</details>
</figure>

<style>
	.chart {
		margin: 0;
		/* Room for the y-axis labels on the left. */
		padding-left: 36px;
	}
	.plot {
		position: relative;
		height: 200px;
		margin-top: 22px;
	}
	.grid {
		position: absolute;
		left: 0;
		right: 0;
		border-top: 1px solid var(--line);
	}
	.grid span {
		position: absolute;
		right: calc(100% + 8px);
		top: -8px;
		font-size: 11px;
		line-height: 1;
		color: var(--ink-3);
		font-variant-numeric: tabular-nums;
	}
	.columns {
		position: absolute;
		inset: 0;
		display: flex;
		align-items: flex-end;
	}
	.slot {
		position: relative;
		flex: 1;
		height: 100%;
		display: flex;
		align-items: flex-end;
		justify-content: center;
		padding: 0;
		border: 0;
		background: none;
		font: inherit;
		outline: none;
		cursor: default;
	}
	.slot.active {
		background: color-mix(in srgb, var(--paper-2) 70%, transparent);
	}
	.slot:focus-visible {
		box-shadow: inset 0 0 0 2px var(--accent);
	}
	.bar {
		display: block;
		position: relative;
		width: calc(100% - 2px);
		max-width: 24px;
		/* A sliver for small values, so a month with one vibe is still visible. */
		min-height: 2px;
		border-radius: 4px 4px 0 0;
		background: var(--accent);
	}
	.slot.active .bar {
		filter: brightness(1.15);
	}
	.cap {
		position: absolute;
		bottom: calc(100% + 4px);
		left: 50%;
		transform: translateX(-50%);
		font-size: 12px;
		font-weight: 600;
		color: var(--ink);
		white-space: nowrap;
	}
	.tip {
		position: absolute;
		z-index: 2;
		bottom: calc(100% + 6px);
		left: 50%;
		display: flex;
		flex-direction: column;
		padding: 6px 10px;
		border: 1px solid var(--line);
		border-radius: 8px;
		background: var(--card);
		box-shadow: var(--shadow);
		white-space: nowrap;
		font-size: 12px;
		pointer-events: none;
	}
	.tip.left {
		left: auto;
		right: 50%;
	}
	.tip strong {
		font-size: 15px;
	}
	.tip span {
		color: var(--ink-2);
	}
	.axis {
		display: flex;
		margin-top: 6px;
		font-size: 11px;
		color: var(--ink-3);
	}
	/* A flex box centres a label wider than its column on the column, overflowing both ways. */
	.axis span {
		flex: 1;
		min-width: 0;
		display: flex;
		justify-content: center;
		white-space: nowrap;
	}
	details {
		margin-top: 12px;
		font-size: 13px;
	}
	summary {
		cursor: pointer;
		color: var(--ink-2);
	}
	table {
		margin-top: 8px;
		border-collapse: collapse;
		font-variant-numeric: tabular-nums;
	}
	th,
	td {
		padding: 3px 16px 3px 0;
		text-align: left;
		border-bottom: 1px solid var(--line);
	}
	th {
		font-weight: 600;
		color: var(--ink-2);
	}
	td:last-child,
	th:last-child {
		text-align: right;
	}
</style>
