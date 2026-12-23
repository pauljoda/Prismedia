<script lang="ts">
  import { Palette } from "@lucide/svelte";
  import { Badge, Button, Checkbox, Meter, PaperCut, PaperFan, Panel, Paper, StatusLed, TextInput, Toggle } from "@prismedia/ui-svelte";
  import { entityKindIcon } from "$lib/entities/entity-kind-icons";
  import { entityPaper } from "$lib/entities/entity-paper";
  import { ENTITY_KIND, labelForEntityKind } from "$lib/entities/entity-codes";
  import LogoMark from "$lib/components/LogoMark.svelte";
  import PageHeader from "$lib/components/PageHeader.svelte";
  import PrismediaLoadingMark from "$lib/components/PrismediaLoadingMark.svelte";
  import UiFoundationPreview from "$lib/components/UiFoundationPreview.svelte";
  import UiSelectSamples from "$lib/components/UiSelectSamples.svelte";
  import AcquisitionTransferPreview from "$lib/components/acquisitions/AcquisitionTransferPreview.svelte";

  /** One kind for each paper, in the order light leaves the prism. */
  const kinds = Object.values(ENTITY_KIND)
    .filter((kind, index, all) => all.findIndex((other) => entityPaper(other) === entityPaper(kind)) === index)
    .sort((a, b) => entityPaper(a).order - entityPaper(b).order);

  let checked = $state(true);
  let on = $state(true);
  let replay = $state(0);
</script>

<svelte:head><title>Design language · Prismedia</title></svelte:head>

<div class="grid gap-8" style={Paper.violet.style}>
  <PageHeader title="Design language" icon={Palette} />

  <section class="grid gap-4">
    <h2 class="text-2xl">Mark</h2>
    <div class="flex flex-wrap items-end gap-8">
      {#each [128, 64, 32, 24, 16] as size (size)}<LogoMark {size} alt="" />{/each}
      <PrismediaLoadingMark label="Loading" />
    </div>
  </section>

  <section class="grid gap-4">
    <div class="flex items-center gap-3">
      <h2 class="text-2xl">Papers</h2>
      <Button size="sm" onclick={() => (replay += 1)}>Replay</Button>
    </div>
    {#key replay}
      <ul class="papers">
        {#each kinds as kind, index (kind)}
          {@const Icon = entityKindIcon(kind)}
          <li class="deal" style={`${entityPaper(kind).style}--deal:${index}`}>
            <span class="swatch"><PaperFan title={labelForEntityKind(kind)} /></span>
            <span class="flex items-center gap-2 text-label"><Icon class="size-4" color="var(--entity-accent)" />{entityPaper(kind).name}</span>
          </li>
        {/each}
      </ul>
      <div class="cuts">
        {#each kinds.slice(0, 3) as kind, index (kind)}
          <div class="cut" style={entityPaper(kind).style}>
            <PaperCut at="38%" sheets={index === 0 ? 2 : index === 1 ? 3 : 4} />
            <h3 class="text-xl">{labelForEntityKind(kind)}</h3>
          </div>
        {/each}
      </div>
    {/key}
  </section>

  <section class="grid gap-4">
    <h2 class="text-2xl">Type</h2>
    <p class="font-heading text-5xl font-medium">Geologica</p>
    <p class="text-lg">Hanken Grotesk 0123456789</p>
    <p class="font-reading text-lg">Literata</p>
  </section>

  <section class="grid gap-4">
    <h2 class="text-2xl">Controls</h2>
    <Panel class="gap-5 p-5">
      <div class="flex flex-wrap items-center gap-3">
        <Button variant="primary">Primary</Button>
        <Button>Raised</Button>
        <Button variant="ghost">Ghost</Button>
        <Button variant="danger">Delete</Button>
        <Badge>Badge</Badge>
        <StatusLed status="active" />
        <Checkbox {checked} onchange={(next) => (checked = next)} />
        <Toggle checked={on} ariaLabel="Switch" onchange={(next) => (on = next)} />
      </div>
      <TextInput placeholder="Text" aria-label="Example text field" />
      <Meter value={62} label="Meter" showValue />
    </Panel>
    <UiSelectSamples />
    <UiFoundationPreview />
    <AcquisitionTransferPreview />
  </section>
</div>

<style>
  .papers { display: grid; grid-template-columns: repeat(auto-fill, minmax(8.5rem, 1fr)); gap: 1rem; margin: 0; padding: 0; list-style: none; }
  .papers li { display: grid; gap: 0.5rem; }
  .swatch { position: relative; aspect-ratio: 1; border-radius: var(--radius-md); box-shadow: var(--shadow-card); }
  .cuts { display: grid; grid-template-columns: repeat(auto-fit, minmax(16rem, 1fr)); gap: 1rem; }
  .cut { position: relative; isolation: isolate; height: 9rem; padding: 1rem; border-radius: var(--radius-lg); background: var(--color-surface-1); box-shadow: var(--shadow-panel); overflow: hidden; }
  .cut > :global(.paper-cut) { z-index: -1; }
</style>
