<script lang="ts">
	import { page as appPage } from '$app/state';

	let { page, pageSize, total }: { page: number; pageSize: number; total: number } = $props();

	const pages = $derived(Math.max(1, Math.ceil(total / pageSize)));

	function href(p: number) {
		const params = new URLSearchParams(appPage.url.search);
		if (p === 1) params.delete('page');
		else params.set('page', String(p));
		const qs = params.toString();
		return `${appPage.url.pathname}${qs ? `?${qs}` : ''}`;
	}
</script>

{#if pages > 1}
	<nav class="pager" aria-label="Pagination">
		{#if page > 1}<a class="btn" href={href(page - 1)}>← Previous</a>{/if}
		<span class="muted">Page {page} of {pages}</span>
		{#if page < pages}<a class="btn" href={href(page + 1)}>Next →</a>{/if}
	</nav>
{/if}

<style>
	.pager {
		display: flex;
		align-items: center;
		justify-content: center;
		gap: 16px;
		padding: 24px 0 8px;
	}
</style>
