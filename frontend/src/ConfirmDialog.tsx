import { useRef } from 'react';
import { create } from 'zustand';
import { Button } from '@/components/ui/button';
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog';
import { Trash2, X } from './icons';
import { useWorkspace } from './store';

type Confirmation = { title: string; message: string; confirmLabel: string; cancelLabel?: string; variant?: 'default' | 'destructive'; onConfirm: () => void; onCancel?: () => void; alternative?: { label: string; select: () => void } };
export const useConfirmation = create<{
  pending: Confirmation | null;
  open: (request: Confirmation) => void;
  close: () => void;
}>((set) => ({
  pending: null,
  open: (pending) => set((state) => (state.pending ? state : { pending })),
  close: () => set({ pending: null }),
}));

export function confirmComponentDeletion() {
  const workspace = useWorkspace.getState();
  const { selected, selectedIds } = workspace;
  const count = selectedIds.length;
  if (!count) return;
  const node = workspace.document?.graph.nodes.find((n) => n.id === selected);
  const component = workspace.document?.components.find((c) => c.id === node?.connectorId);
  useConfirmation.getState().open({
    title: count > 1 ? `Delete ${count} nodes?` : component ? `Delete node “${component.name}”?` : 'Delete node?',
    message: count > 1
      ? 'This removes the selected nodes and their connections. You can restore them with Undo.'
      : 'This removes the node and its connections from the workflow. You can restore it with Undo.',
    confirmLabel: count > 1 ? 'Delete nodes' : 'Delete node',
    onConfirm: () => {
      const current = useWorkspace.getState();
      if (current.selectedIds === selectedIds) current.remove();
    },
  });
}

export function chooseProjectAction(options: {
  title: string;
  message: string;
  confirmLabel: string;
  alternativeLabel?: string;
  variant?: Confirmation['variant'];
}): Promise<'confirm' | 'alternative' | 'cancel'> {
  if (useConfirmation.getState().pending) return Promise.resolve('cancel');
  return new Promise(resolve => useConfirmation.getState().open({
    ...options,
    variant: options.variant ?? 'default',
    alternative: options.alternativeLabel
      ? { label: options.alternativeLabel, select: () => resolve('alternative') }
      : undefined,
    onConfirm: () => resolve('confirm'),
    onCancel: () => resolve('cancel'),
  }));
}

export function ConfirmDialog() {
  const { pending, close } = useConfirmation();
  const cancel = useRef<HTMLButtonElement>(null);
  const previousFocus = useRef<HTMLElement | null>(null);
  return (
    <Dialog
      open={Boolean(pending)}
      onOpenChange={(open) => {
        if (!open) { close(); pending?.onCancel?.(); }
      }}
    >
      {pending && (
        <DialogContent
          className="confirmation-content"
          showCloseButton={false}
          onPointerDownOutside={(event) => event.preventDefault()}
          onOpenAutoFocus={(event) => {
            event.preventDefault();
            const active = document.activeElement;
            previousFocus.current = active instanceof HTMLElement ? active : null;
            cancel.current?.focus();
          }}
          onCloseAutoFocus={(event) => {
            event.preventDefault();
            previousFocus.current?.focus();
            previousFocus.current = null;
          }}
        >
          <DialogClose asChild>
            <Button
              className="confirmation-close-button"
              variant="ghost"
              size="icon-sm"
              aria-label="Close confirmation"
            >
              <X size={16} />
            </Button>
          </DialogClose>
          <DialogHeader className="confirmation-content-header">
            <DialogTitle>{pending.title}</DialogTitle>
            <DialogDescription>{pending.message}</DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <DialogClose asChild>
              <Button ref={cancel} variant="outline">
                {pending.cancelLabel ?? 'Cancel'}
              </Button>
            </DialogClose>
            {pending.alternative && (
              <Button variant="outline" onClick={() => { close(); pending.alternative?.select(); }}>
                {pending.alternative.label}
              </Button>
            )}
            <Button
              variant={pending.variant ?? 'destructive'}
              onClick={() => {
                close();
                void pending.onConfirm();
              }}
            >
              {pending.variant !== 'default' && <Trash2 size={16} />}
              {pending.confirmLabel}
            </Button>
          </DialogFooter>
        </DialogContent>
      )}
    </Dialog>
  );
}
