import React, { useState } from 'react';
import { useApplication } from './context';
import { ErrorMessage, useLoad } from './ui';
import { put, read } from './workspace-api';

type Width = 'small' | 'medium' | 'full';
type Height = 'auto' | 'short' | 'tall';
type Layout = { order: string[]; sizes: Record<string, { width: Width; height: Height }>; hidden?: string[] };
type Module = { id: string; content: React.ReactElement; fullWidth: boolean };

function modulesFrom(children: React.ReactNode): Module[] {
  const modules: Module[] = [];
  React.Children.forEach(children, child => {
    if (!React.isValidElement<{ title?: string; children?: React.ReactNode; className?: string }>(child)) return;
    if (child.type === React.Fragment) modules.push(...modulesFrom(child.props.children));
    else {
      const id = child.props.title || child.key?.toString();
      if (!id || modules.some(module => module.id === id)) throw new Error('Dashboard modules require unique titles or explicit keys.');
      modules.push({ id, content: child, fullWidth: child.props.className?.includes('dashboard-queue') ?? false });
    }
  });
  if (new Set(modules.map(module => module.id)).size !== modules.length) throw new Error('Dashboard modules require unique titles or explicit keys.');
  return modules;
}

function readLayout(value: unknown): Layout {
  if (!value || typeof value !== 'object' || !('order' in value) || !('sizes' in value) ||
    !Array.isArray(value.order) || !value.order.every(id => typeof id === 'string') ||
    !value.sizes || typeof value.sizes !== 'object' || Array.isArray(value.sizes) ||
    ('hidden' in value && (!Array.isArray(value.hidden) || !value.hidden.every(id => typeof id === 'string')))) {
    throw new Error('Saved dashboard layout is invalid. Reload the saved layout before editing.');
  }
  const sizes: Layout['sizes'] = {};
  for (const [id, size] of Object.entries(value.sizes)) {
    if (!size || typeof size !== 'object' || !('width' in size) || !('height' in size) ||
      (size.width !== 'small' && size.width !== 'medium' && size.width !== 'full') ||
      (size.height !== 'auto' && size.height !== 'short' && size.height !== 'tall')) {
      throw new Error('Saved dashboard sizes are invalid. Reload the saved layout before editing.');
    }
    sizes[id] = { width: size.width, height: size.height };
  }
  return { order: value.order, sizes, hidden: 'hidden' in value ? value.hidden as string[] : [] };
}

export function DashboardLayout({ children }: { children: React.ReactNode }) {
  const { api, profile, refresh } = useApplication();
  const key = `clteam.dashboard-layout.v2.${profile.id}`;
  const [reload, setReload] = useState(0);
  const saved = useLoad(async () => {
    const preference = await read(api, '/me/dashboard-layout');
    return { ...preference, layout: readLayout(preference.layout) };
  }, [api, profile.id, reload]);
  const [edited, setEdited] = useState<Layout>();
  const [persisted, setPersisted] = useState<{ version: string | null }>();
  const [editing, setEditing] = useState(false);
  const [busy, setBusy] = useState(false);
  const [saveFailed, setSaveFailed] = useState(false);
  const [error, setError] = useState<unknown>();
  const [message, setMessage] = useState('');
  const [dragging, setDragging] = useState<string>();
  const [dropTarget, setDropTarget] = useState<string>();
  const modules = modulesFrom(children);
  const layout = edited || saved.data?.layout || { order: [], sizes: {} };
  const ordered = [...new Set([...layout.order, ...modules.map(module => module.id)])]
    .flatMap(id => modules.filter(module => module.id === id));
  const visible = ordered.filter(module => !layout.hidden?.includes(module.id));

  const unavailable = busy || saved.loading || !!saved.error;
  async function save(next: Layout, description: string) {
    if (unavailable) return;
    setEdited(next);
    setBusy(true);
    setError(undefined);
    setSaveFailed(false);
    setMessage('Saving layout...');
    try {
      const result = await put(api, '/me/dashboard-layout', {
        layout: { ...next, hidden: next.hidden || [] }, version: (persisted || saved.data)?.version ?? null,
      });
      setPersisted(result);
      setMessage(`${description} Saved to your account across browsers and devices.`);
    } catch (reason) {
      setError(reason);
      setSaveFailed(true);
      setMessage('Layout changes are not saved. Retry saving, or reload the saved layout to discard these changes.');
    } finally { setBusy(false); }
  }
  function move(id: string, index: number) {
    const order = [...new Set([...layout.order, ...modules.map(module => module.id)])].filter(value => value !== id);
    const before = ordered.filter(module => module.id !== id)[index]?.id;
    order.splice(before ? order.indexOf(before) : order.length, 0, id);
    save({ ...layout, order }, `${id} moved to position ${index + 1}.`);
  }
  return <div className="dashboard-layout">
    <div className="dashboard-layout-controls">
      <button aria-pressed={editing} disabled={unavailable} onClick={() => setEditing(!editing)}>
        {editing ? 'Finish layout' : 'Customize layout'}
      </button>
      <button disabled={unavailable} onClick={() => save({ order: [], sizes: {} }, 'Default modules, order, and sizes restored.')}>Reset layout</button>
      <p className="muted">All required modules are enabled by default. Choose which to show; Reset layout restores them.
        {' '}{visible.length} of {modules.length} modules shown. One personal layout is saved to your account.
        {' '}Only widgets authorized for your roles in the selected building, plus shared widgets, are available.</p>
    </div>
    <ErrorMessage error={error || saved.error} />
    {saved.loading && <p role="status">Loading your saved layout...</p>}
    <p role="status" className="muted">{message}</p>
    {saveFailed && <button disabled={unavailable} onClick={() => save(layout, 'Layout changes saved.')}>Retry saving layout</button>}
    {(!!saved.error || !!error) && <button disabled={busy} onClick={() => {
      setEdited(undefined); setPersisted(undefined); setError(undefined); setSaveFailed(false); setMessage('');
      refresh();
      setReload(value => value + 1);
    }}>Reload saved layout</button>}
    {editing && <>
      <fieldset className="dashboard-module-picker" disabled={unavailable}><legend>Choose modules</legend>
        <p className="muted">Select modules by name from your authorized role widgets and shared widgets.</p>
        <div>{ordered.map(module => <label key={module.id}>
          <input type="checkbox" checked={!layout.hidden?.includes(module.id)} onChange={event => {
            const hidden = new Set(layout.hidden);
            if (event.target.checked) hidden.delete(module.id); else hidden.add(module.id);
            save({ ...layout, hidden: [...hidden] }, `${module.id} ${event.target.checked ? 'shown' : 'hidden'}.`);
          }} />{module.id}
        </label>)}</div>
      </fieldset>
      <p className="muted">Drag a named module handle onto another module to place it before that module.
        {' '}Use Move earlier or Move later for keyboard or touch placement. Width and height controls resize each module.</p>
    </>}
    {visible.length === 0 && <p className="empty">No modules selected. Choose Customize layout to select modules by name, or Reset layout to restore all defaults.</p>}
    <div className="dashboard-modules">
      {visible.map((module, index) => {
        const size = layout.sizes[module.id] || { width: module.fullWidth ? 'full' : 'small', height: 'auto' };
        return <div key={module.id} data-module={module.id}
          className={`dashboard-module dashboard-width-${size.width} dashboard-height-${size.height}${dragging === module.id ? ' dashboard-module-dragging' : ''}${dropTarget === module.id ? ' dashboard-module-drop-target' : ''}`}
          onDragOver={event => {
            if (!editing || unavailable || !dragging || dragging === module.id) return;
            event.preventDefault();
            event.dataTransfer.dropEffect = 'move';
            setDropTarget(module.id);
          }}
          onDragLeave={event => {
            if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setDropTarget(undefined);
          }}
          onDrop={event => {
            if (!editing || unavailable) return;
            event.preventDefault();
            const id = event.dataTransfer.getData('text/plain');
            if (event.dataTransfer.getData('application/x-dashboard-scope') === key &&
              id !== module.id && visible.some(item => item.id === id)) {
              move(id, ordered.filter(item => item.id !== id).findIndex(item => item.id === module.id));
            }
            setDragging(undefined);
            setDropTarget(undefined);
          }}>
          {editing && <fieldset className="dashboard-module-controls" disabled={unavailable} aria-label={`Layout for ${module.id}`}>
            <strong className="dashboard-module-name">{module.id}</strong>
            <button className="dashboard-drag-handle" draggable onDragStart={event => {
              if (unavailable) { event.preventDefault(); return; }
              event.dataTransfer.setData('text/plain', module.id);
              event.dataTransfer.setData('application/x-dashboard-scope', key);
              event.dataTransfer.effectAllowed = 'move';
              setDragging(module.id);
            }} onDragEnd={() => { setDragging(undefined); setDropTarget(undefined); }}
              aria-label={`Drag module: ${module.id}`}>Drag to move</button>
            <button disabled={index === 0} aria-label={`Move earlier: ${module.id}`}
              onClick={() => move(module.id, ordered.findIndex(item => item.id === visible[index - 1].id))}>Move earlier</button>
            <button disabled={index === visible.length - 1} aria-label={`Move later: ${module.id}`}
              onClick={() => move(module.id, ordered.findIndex(item => item.id === visible[index + 1].id))}>Move later</button>
            <label>Width<select aria-label={`Width for ${module.id}`} value={size.width} onChange={event =>
              save({ ...layout, sizes: { ...layout.sizes, [module.id]: { ...size, width: event.target.value as Width } } }, `${module.id} width changed.`)}>
              <option value="small">Small</option><option value="medium">Medium</option><option value="full">Full row</option>
            </select></label>
            <label>Height<select aria-label={`Height for ${module.id}`} value={size.height} onChange={event =>
              save({ ...layout, sizes: { ...layout.sizes, [module.id]: { ...size, height: event.target.value as Height } } }, `${module.id} height changed.`)}>
              <option value="auto">Fit content</option><option value="short">Short</option><option value="tall">Tall</option>
            </select></label>
          </fieldset>}
          <div className="dashboard-module-body" tabIndex={size.height === 'auto' ? undefined : 0}
            role={size.height === 'auto' ? undefined : 'region'} aria-label={`${module.id} scrollable content`}>
            {module.content}
          </div>
        </div>;
      })}
    </div>
  </div>;
}
