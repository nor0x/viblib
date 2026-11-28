<script lang="ts">
	import { page } from '$app/state';
</script>

<div class="empty">
	<h1>{page.status}</h1>
	<p>{page.error?.message}</p>
	<a class="btn" href="/">Back to the vibes</a>
</div>
