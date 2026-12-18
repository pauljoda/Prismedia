<script lang="ts">
  import type { Snippet } from "svelte";
  import { Panel, flyUp } from "@prismedia/ui-svelte";

  interface Props {
    title?: string;
    subtitle?: string;
    /** Wider panel for multi-column steps (setup review). */
    wide?: boolean;
    children: Snippet;
  }

  let { title, subtitle, wide = false, children }: Props = $props();
</script>

<!-- Only the neutral public brand is appropriate before authentication. -->
<div class="auth-shell flex min-h-dvh items-center justify-center px-4 py-8">
  <div class={["min-w-0 w-full", wide ? "max-w-xl" : "max-w-md"]} transition:flyUp={{ duration: 300 }}>
    <Panel class="gap-5 p-5 sm:gap-6 sm:p-7">
      <div class="space-y-4">
        <div class="flex items-center gap-2.5">
          <img src="/brand/prismedia-logo.png" alt="" class="size-9" />
          <span class="font-heading text-sm font-semibold tracking-[0.16em] uppercase">Prismedia</span>
        </div>
        <div class="auth-divider h-px" aria-hidden="true"></div>
        <h1 class="font-heading text-2xl font-semibold tracking-tight">{title ?? "Prismedia"}</h1>
        {#if subtitle}<p class="text-sm text-text-muted">{subtitle}</p>{/if}
      </div>
      {@render children()}
    </Panel>
  </div>
</div>

<style>
  .auth-shell {
    background:
      radial-gradient(ellipse 60% 70% at 24% 16%, color-mix(in srgb, var(--color-material-spectrum-orange) 9%, transparent), transparent),
      radial-gradient(ellipse 60% 70% at 78% 72%, color-mix(in srgb, var(--color-material-spectrum-blue) 12%, transparent), transparent),
      var(--color-bg);
  }

  .auth-divider {
    background: linear-gradient(to right, var(--color-border-default) 32%, var(--color-spectrum-red),
      var(--color-spectrum-orange), var(--color-spectrum-yellow), var(--color-spectrum-green),
      var(--color-spectrum-cyan), var(--color-spectrum-blue), var(--color-spectrum-violet), var(--color-spectrum-magenta));
    opacity: 0.55;
  }
</style>
