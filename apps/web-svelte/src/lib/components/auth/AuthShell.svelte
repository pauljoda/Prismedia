<script lang="ts">
  import type { Snippet } from "svelte";
  import LogoMark from "$lib/components/LogoMark.svelte";
  import { Panel, Paper } from "@prismedia/ui-svelte";

  interface Props {
    title?: string;
    subtitle?: string;
    /** Wider panel for multi-column steps (setup review). */
    wide?: boolean;
    children: Snippet;
  }

  let { title, subtitle, wide = false, children }: Props = $props();
</script>

<div class="auth-shell relative isolate flex min-h-dvh items-center justify-center px-4 py-8">
  <div class="fan" aria-hidden="true">
    {#each Paper.all as paper, index (paper.name)}
      <span style:--sheet={index} style:--tone={paper.bright}><i></i></span>
    {/each}
  </div>
  <div class={["min-w-0 w-full", wide ? "max-w-xl" : "max-w-md"]}>
    <Panel variant="elevated" class="panel gap-5 p-6 sm:gap-6 sm:p-8">
      <div class="space-y-4">
        <div class="flex items-center gap-2.5">
          <LogoMark size={38} alt="" />
          <span class="font-heading text-2xl font-semibold tracking-[-0.03em]">Prismedia</span>
        </div>
        <h1 class="text-3xl">{title ?? "Prismedia"}</h1>
        {#if subtitle}<p class="text-sm text-text-muted">{subtitle}</p>{/if}
      </div>
      {@render children()}
    </Panel>
  </div>
</div>

<style>
  .auth-shell { overflow: hidden; }

  /* Every kind's paper, fanned from one point below the room as the mark is. */
  .fan {
    --reach: max(150vw, 170vh);
    position: absolute;
    inset: 0;
    z-index: -1;
  }

  .fan span {
    position: absolute;
    left: -12vw;
    bottom: -30vh;
    width: var(--reach);
    height: var(--reach);
    transform-origin: 0 100%;
    transform: rotate(calc(-60deg + var(--sheet) * 8.2deg));
    filter: drop-shadow(-2px -3px 5px rgb(0 0 0 / 0.42));
    animation: open-hand 900ms var(--ease-enter) backwards;
    animation-delay: calc(var(--sheet) * 26ms);
  }

  .fan i {
    position: absolute;
    inset: 0;
    background: var(--paper-grain) 0 0 / 256px var(--tone);
    clip-path: polygon(0 100%, 100% 72%, 100% 100%);
  }

  .auth-shell :global(.panel) { animation: sheet-land 420ms var(--ease-enter) 260ms backwards; }

  @keyframes open-hand { from { transform: rotate(48deg); } }
</style>
