import { useState, type ReactNode } from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle, DialogTrigger } from '@/components/ui/dialog';
import { Maximize2, X } from './icons';

export function ExpandedNodeEditor({ title, nodeName, children }: {
  title: string;
  nodeName: string;
  children: ReactNode;
}) {
  const [open, setOpen] = useState(false);
  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogTrigger asChild>
        <Button type="button" variant="outline" className="mb-3">
          <Maximize2 size={15} /> {title}
        </Button>
      </DialogTrigger>
      {!open && children}
      <DialogContent
        className="api-dialog node-edit-dialog"
        showCloseButton={false}
        onInteractOutside={event => event.preventDefault()}
        onKeyDown={event => event.stopPropagation()}
      >
        <header className="api-dialog-header">
          <div>
            <DialogTitle>{title}</DialogTitle>
            <DialogDescription>{nodeName}</DialogDescription>
          </div>
          <DialogClose asChild>
            <Button type="button" variant="ghost" className="size-11" aria-label="Close editor">
              <X size={18} />
            </Button>
          </DialogClose>
        </header>
        <div className="node-edit-content">{open && children}</div>
      </DialogContent>
    </Dialog>
  );
}
