<script lang="ts">
  import { fetchStorageIssues } from "$lib/api/attention";
  import type { AttentionStorageIssue } from "$lib/api/generated/model";
  import ConfirmDialog from "$lib/components/entities/ConfirmDialog.svelte";
  import { libraryRescanConfirmation } from "$lib/files/file-actions";
  import { useNsfw } from "$lib/nsfw/store.svelte";
  import { useSession } from "$lib/stores/session.svelte";

  interface Props {
    rootId: string;
    label: string;
    onConfirm: () => Promise<void>;
    onClose: () => void;
  }

  let { rootId, label, onConfirm, onClose }: Props = $props();
  const session = useSession();
  const nsfw = useNsfw();
  let checking = $state(true);
  let failed = $state(false);
  let issue = $state.raw<AttentionStorageIssue>();
  const confirmation = $derived(libraryRescanConfirmation(label, onConfirm, issue));

  // Read the warning only when a full rescan is requested. An unavailable check must
  // never remove the existing confirmation or leave an old root's count on screen.
  $effect(() => {
    const id = rootId;
    checking = session.isAdmin;
    failed = false;
    issue = undefined;
    if (!session.isAdmin) return;
    const controller = new AbortController();
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(5000)]);
    void fetchStorageIssues(nsfw.mode === "off", signal).then(issues => {
      if (controller.signal.aborted) return;
      issue = issues.find(item => item.libraryRootId === id);
    }).catch(() => {
      if (!controller.signal.aborted) failed = true;
    }).finally(() => {
      if (!controller.signal.aborted) checking = false;
    });
    return () => controller.abort();
  });
</script>

<ConfirmDialog open {...confirmation} {onClose} confirmDisabled={checking || !session.isAdmin}
  message={!session.isAdmin ? "Only an administrator can rescan a library."
    : checking ? "Checking for missing files…"
    : failed ? `Couldn’t check for missing files. ${confirmation.message}` : confirmation.message} />
