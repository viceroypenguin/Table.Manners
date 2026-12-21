import { Plus, Table2, Terminal, X } from 'lucide-react';
import { useLayoutEffect, useRef } from 'react';
import type { KeyboardEvent } from 'react';
import type { Table } from './api';

interface QueryTab {
  id: string;
  title: string;
  table?: Table;
}

interface QueryTabsProps {
  tabs: readonly QueryTab[];
  activeId?: string;
  onSelect: (id: string) => void;
  onClose: (id: string) => void;
  onAdd: () => void;
}

export default function QueryTabs({ tabs, activeId, onSelect, onClose, onAdd }: QueryTabsProps) {
  const tabButtons = useRef(new Map<string, HTMLButtonElement>());
  const addButton = useRef<HTMLButtonElement>(null);
  const closingId = useRef<string | undefined>(undefined);
  const focusableId = tabs.find((tab) => tab.id === activeId)?.id ?? tabs[0]?.id;

  useLayoutEffect(() => {
    if (closingId.current !== undefined && !tabButtons.current.has(closingId.current)) {
      closingId.current = undefined;
      const focusable = focusableId === undefined ? undefined : tabButtons.current.get(focusableId);
      (focusable ?? addButton.current)?.focus({ preventScroll: true });
    }
  }, [focusableId, tabs]);

  useLayoutEffect(() => {
    if (activeId !== undefined) {
      tabButtons.current.get(activeId)?.parentElement?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
    }
  }, [activeId]);

  function closeTab(id: string) {
    closingId.current = id;
    onClose(id);
  }

  function handleTabKey(event: KeyboardEvent<HTMLButtonElement>, index: number) {
    if (event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;

    let nextIndex: number;
    switch (event.key) {
      case 'ArrowLeft':
        nextIndex = (index + tabs.length - 1) % tabs.length;
        break;
      case 'ArrowRight':
        nextIndex = (index + 1) % tabs.length;
        break;
      case 'Home':
        nextIndex = 0;
        break;
      case 'End':
        nextIndex = tabs.length - 1;
        break;
      case 'Delete':
        event.preventDefault();
        closeTab(tabs[index].id);
        return;
      default:
        return;
    }

    event.preventDefault();
    const next = tabs[nextIndex].id;
    onSelect(next);
    tabButtons.current.get(next)?.focus({ preventScroll: true });
  }

  return (
    <div className="query-tabs">
      <div className="query-tablist" role="tablist" aria-label="Query tabs">
        {tabs.map((tab, index) => {
          const active = tab.id === activeId;
          const Icon = tab.table ? Table2 : Terminal;
          const title = tab.table ? [tab.table.schema, tab.table.name].filter(Boolean).join('.') : tab.title;

          return (
            <div key={tab.id} className={`query-tab${active ? ' query-tab-active' : ''}`} role="presentation">
              <button
                ref={(button) => {
                  if (button) tabButtons.current.set(tab.id, button);
                  else tabButtons.current.delete(tab.id);
                }}
                id={`${tab.id}-tab`}
                type="button"
                role="tab"
                aria-controls={`${tab.id}-panel`}
                aria-selected={active}
                aria-keyshortcuts="Delete"
                tabIndex={tab.id === focusableId ? 0 : -1}
                className="query-tab-select"
                title={title}
                onClick={() => onSelect(tab.id)}
                onKeyDown={(event) => handleTabKey(event, index)}
              >
                <Icon size={15} aria-hidden="true" />
                <span>{tab.title}</span>
              </button>
              <button
                type="button"
                className="query-tab-close"
                aria-label={`Close ${title}`}
                title={`Close ${title}`}
                tabIndex={-1}
                onClick={() => closeTab(tab.id)}
              >
                <X size={14} aria-hidden="true" />
              </button>
            </div>
          );
        })}
      </div>
      <button ref={addButton} type="button" className="query-tab-add" onClick={onAdd}>
        <Plus size={15} aria-hidden="true" />
        <span>New query</span>
      </button>
    </div>
  );
}
