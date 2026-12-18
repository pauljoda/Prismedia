<script lang="ts">
  import { onMount } from "svelte";
  import { loginDestination } from "$lib/components/auth/login-destination";
  import { page } from "$app/state";
  import { KeyRound, Loader2, UserRound } from "@lucide/svelte";
  import { Button } from "@prismedia/ui-svelte";
  import AuthShell from "$lib/components/auth/AuthShell.svelte";
  import TextField from "$lib/components/forms/TextField.svelte";
  import PasswordField from "$lib/components/forms/PasswordField.svelte";
  import { fetchSetupStatusWithRetry, login } from "$lib/api/auth";
  import { ApiError } from "$lib/api/orval-fetch";

  let username = $state("");
  let password = $state("");
  let pending = $state(false);
  let error = $state<string | null>(null);

  const expired = $derived(page.url.searchParams.get("expired") === "1");
  const switching = $derived(page.url.searchParams.get("switch") === "1");

  // Self-healing net: however this page was reached (including a boot-time failure that
  // made the root guard fall through), a fresh install must end up on the setup wizard.
  onMount(() => {
    void fetchSetupStatusWithRetry().then((setup) => {
      if (setup?.needsSetup) {
        window.location.replace("/setup");
      }
    });
  });

  async function submit(event: SubmitEvent) {
    event.preventDefault();
    if (pending || !username.trim() || !password) return;
    error = null;
    pending = true;
    try {
      await login({ username: username.trim(), password });
      // Full navigation re-boots the app through the root guard with a fresh session.
      window.location.replace(loginDestination(new URL(page.url.href)));
    } catch (err) {
      pending = false;
      if (err instanceof ApiError && err.status === 429) {
        error = "Too many attempts. Wait a moment and try again.";
      } else if (err instanceof ApiError && err.status === 401) {
        error = "Incorrect username or password.";
      } else {
        error = err instanceof Error ? err.message : "Sign-in failed.";
      }
    }
  }
</script>

<svelte:head>
  <title>Sign in · Prismedia</title>
</svelte:head>

<AuthShell title={switching ? "Sign in with another account" : "Sign in to your library"}>
  {#if expired}
    <p
      class="mb-5 rounded-xs border border-border-subtle bg-surface-2/70 px-3 py-2 text-center text-xs text-text-secondary"
    >
      Your session ended. Sign in to continue.
    </p>
  {/if}

  <form onsubmit={submit} class="flex flex-col gap-4">
    <TextField
      label="Username"
      icon={UserRound}
      value={username}
      onChange={(value) => (username = value)}
      autocomplete="username"
      disabled={pending}
      required
    />
    <PasswordField
      label="Password"
      icon={KeyRound}
      value={password}
      onChange={(value) => (password = value)}
      autocomplete="current-password"
      disabled={pending}
      required
    />

    {#if error}
      <p class="rounded-xs border border-error/40 bg-error/10 px-3 py-2 text-xs text-error" role="alert">
        {error}
      </p>
    {/if}

    <Button type="submit" variant="primary" size="lg" class="mt-2 w-full" disabled={pending || !username.trim() || !password}>
      {#if pending}
        <Loader2 class="size-4 animate-spin" />
        Signing in…
      {:else}
        Sign in
      {/if}
    </Button>
  </form>

  <details class="mt-5 border-t border-border-subtle pt-4 text-sm text-text-muted">
    <summary class="cursor-pointer text-text-secondary">Need help signing in?</summary>
    <p class="mt-3 leading-relaxed">Ask a server administrator to reset your password in Settings under Users.</p>
    <p class="mt-2 leading-relaxed">
      Locked out as an administrator? Set <code class="text-xs text-text-secondary [overflow-wrap:anywhere]">PRISMEDIA_RECOVERY_PASSWORD</code>
      on the server and restart it.
      <a
        href="https://pauljoda.github.io/Prismedia/docs/deployment/authentication#password-recovery"
        target="_blank" rel="noreferrer"
        class="text-text-secondary underline underline-offset-2"
      >Password recovery guide</a>
    </p>
  </details>
</AuthShell>
