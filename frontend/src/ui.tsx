import React, { createContext, startTransition, useActionState, useContext, useEffect, useId, useRef, useState, type FormEvent,
} from 'react';
import { ApiError, type FieldErrors } from './api';
import { Api } from './types';
import { readPage, remove, type PagedPath, type PageItem, type VersionedDeletePath,
} from './workspace-api';

export function ErrorMessage({ error }: { error: unknown }) {
  if (!error) return null;
  return (
    <div className="notice error" role="alert">
    {error instanceof Error ? error.message : 'An unexpected error occurred.'}
    {error instanceof ApiError && error.traceId && (
        <details><summary>Technical details</summary><small>Reference: {error.traceId}</small></details>
      )}
  </div>
  );
}

function sameResource(left: React.DependencyList, right: React.DependencyList) {
  return (
    left.length === right.length && left.every((value, index) => Object.is(value, right[index]))
  );
}

export function useLoad<T>(load: () => Promise<T>, dependencies: React.DependencyList,
  retainWhileRefreshing: boolean | ((previous: React.DependencyList) => boolean) = false,
) {
  const [state, setState] = useState<{
    dependencies: React.DependencyList; data?: T; error?: unknown; loading: boolean;
  }>({ dependencies, loading: true });
  let result = state;
  if (!sameResource(state.dependencies, dependencies)) {
    const retain = typeof retainWhileRefreshing === 'function' ? retainWhileRefreshing(state.dependencies) : retainWhileRefreshing;
    result = { dependencies, loading: true, data: retain ? state.data : undefined,
    };
    setState(result);
  }

  useEffect(() => {
    let active = true;
    function settle(response: { data?: T; error?: unknown }) {
      if (active) setState((current) => sameResource(current.dependencies, dependencies) ?
        { dependencies, loading: false,
          data: response.error && typeof retainWhileRefreshing === 'function' ? current.data : undefined, ...response,
              } : current,
        );
    }
    load().then(
      (data) => settle({ data }),
      (error) => settle({ error }),
    );
    return () => { active = false; };
    // Callers supply the complete resource identity and mutation revision.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, dependencies);
  return { data: result.data, error: result.error, loading: result.loading };
}

const FormErrors = createContext<FieldErrors | undefined>(undefined);

function fieldKey(key: string) {
  return key.split('.').at(-1)?.toLowerCase();
}

export function Field({ label, children, errorKey,
}: { label: string; children: React.ReactNode; errorKey?: string;
}) {
  const errors = useContext(FormErrors);
  const id = useId();
  const control = React.isValidElement<{ name?: string; 'aria-invalid'?: boolean; 'aria-describedby'?: string; 'aria-labelledby'?: string;
    }>(children) &&
    (children.type === 'input' || children.type === 'select' || children.type === 'textarea') ? children : null;
  const key = errorKey ?? control?.props.name;
  const messages = key && errors ? Object.entries(errors).flatMap(([name, values]) =>
    fieldKey(name) === fieldKey(key) ? values : [],
        ) : [];
  return (
    <label className="field"><span id={`${id}-label`}>{label}</span>
      {control && messages.length > 0
        ? React.cloneElement(control, {
            'aria-invalid': true,
            'aria-labelledby':
              control.props['aria-labelledby'] ?? `${id}-label`,
            'aria-describedby': [control.props['aria-describedby'], id]
              .filter(Boolean)
              .join(' '),
          })
        : children}
      {messages.length > 0 && (
        <small id={id} className="field-error">
          {messages.join(' ')}
        </small>
      )}
    </label>
  );
}

type FormResult = { error?: unknown; fields?: FieldErrors; saved?: boolean };

export function ActionForm<T>({
  title,
  children,
  onSubmit,
  submit = 'Save',
  submitDisabled = false,
  onSuccess,
  onError,
  onChange,
  onPendingChange,
  validate,
  destructive = false,
}: {
  title: string;
  children: React.ReactNode;
  onSubmit: (data: FormData) => Promise<T>;
  submit?: string;
  submitDisabled?: boolean;
  onSuccess?: (value: T) => void;
  onChange?: () => void;
  onPendingChange?: (pending: boolean) => void;
  destructive?: boolean;
  onError?: (error: unknown) => void;
  validate?: (data: FormData) => FieldErrors;
}) {
  const form = useRef<HTMLFormElement>(null);
  const submitting = useRef(false);
  const [edited, setEdited] = useState(false);
  const [result, dispatch, pending] = useActionState<FormResult, FormData>(
    async (_, data) => {
      try {
        const fields = validate?.(data);
        if (fields && Object.keys(fields).length)
          return { error: new Error('Check the highlighted fields.'), fields };
        const value = await onSubmit(data);
        onSuccess?.(value);
        return { saved: true };
      } catch (error) {
        const fields =
          error instanceof ApiError ? error.fieldErrors : undefined;
        if (onError && !fields) {
          onError(error);
          return {};
        }
        return { error, fields };
      } finally {
        submitting.current = false;
        onPendingChange?.(false);
      }
    },
    {},
  );
  useEffect(() => {
    if (!pending && !edited && result.fields)
      form.current
        ?.querySelector<HTMLElement>('[aria-invalid="true"]:not(:disabled)')
        ?.focus();
  }, [edited, pending, result]);

  function send(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending || submitting.current) return;
    const data = new FormData(event.currentTarget);
    submitting.current = true;
    onPendingChange?.(true);
    setEdited(false);
    // Keep the native form values on failure and use the existing cookie API transport.
    startTransition(() => dispatch(data));
  }
  const visible = pending || edited ? {} : result;
  return (
    <section className="card">
      <h3>{title}</h3>
      <form
        ref={form}
        onSubmit={send}
        aria-label={title}
        aria-busy={pending}
        onChange={() => {
          setEdited(true);
          onChange?.();
        }}
      >
        <FormErrors.Provider value={visible.fields}>
          <fieldset disabled={pending}>
            {children}
            <button
              className={destructive ? 'danger' : 'primary'}
              type="submit"
              disabled={submitDisabled}
            >
              {pending ? 'Working...' : submit}
            </button>
          </fieldset>
        </FormErrors.Provider>
        <ErrorMessage error={visible.error} />
        {visible.saved && (
          <p className="success" role="status">
            Completed successfully.
          </p>
        )}
      </form>
    </section>
  );
}

export function Collection<P extends PagedPath>({
  api,
  path,
  revision,
  children,
  columns,
  pageSize = 25,
  retainOnRefresh = false,
  accessiblePaging = false,
}: {
  api: Api;
  path: P;
  revision: number;
  children: (item: PageItem<P>) => React.ReactNode;
  columns?: string[];
  pageSize?: number;
  retainOnRefresh?: boolean;
  accessiblePaging?: boolean;
}) {
  const [pagination, setPagination] = useState({ path, pageSize, page: 1 });
  const [readAttempt, setReadAttempt] = useState(0);
  const page =
    pagination.path === path && pagination.pageSize === pageSize
      ? pagination.page
      : 1;
  if (pagination.path !== path || pagination.pageSize !== pageSize)
    setPagination({ path, pageSize, page });
  const { data, error, loading } = useLoad(
    () => readPage(api, path, page, pageSize),
    [api, path, page, pageSize, revision, readAttempt],
    retainOnRefresh &&
      (([oldApi, oldPath, oldPage, oldPageSize]) =>
        oldApi === api &&
        oldPath === path &&
        oldPage === page &&
        oldPageSize === pageSize),
  );
  const previousUnavailable = loading || !data || page <= 1;
  const nextUnavailable = loading || !data || page * data.pageSize >= data.total;
  return (
    <section className="collection">
      <ErrorMessage error={error} />
      {!!error && (
        <button
          type="button"
          onClick={() => setReadAttempt((attempt) => attempt + 1)}
        >
          Retry loading records
        </button>
      )}
      {loading && !accessiblePaging && <p role="status">Loading...</p>}
      {data && (
        <>
          {data.items.length === 0 ? (
            <p className="empty">No records found.</p>
          ) : columns ? (
            <div className="table-scroll">
              <table>
                <thead>
                  <tr>
                    {columns.map((c) => (
                      <th key={c} scope="col">
                        {c}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {data.items.map((item) => (
                    <tr key={item.id}>{children(item)}</tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <div className="cards">
              {data.items.map((item) => (
                <React.Fragment key={item.id}>{children(item)}</React.Fragment>
              ))}
            </div>
          )}
        </>
      )}
      {(data || accessiblePaging) && (
        <div className="pager">
          <button
            type="button"
            disabled={!accessiblePaging && page <= 1}
            aria-disabled={accessiblePaging ? previousUnavailable : undefined}
            onClick={() => {
              if (!accessiblePaging || !previousUnavailable) setPagination({ path, pageSize, page: page - 1 });
            }}
          >
            Previous
          </button>
          <span role={accessiblePaging ? "status" : undefined}>
            {accessiblePaging && loading ? "Loading..." : data && `Page ${page} · ${data.total} records`}
          </span>
          <button
            type="button"
            disabled={!accessiblePaging && !!data && page * data.pageSize >= data.total}
            aria-disabled={accessiblePaging ? nextUnavailable : undefined}
            onClick={() => {
              if (!accessiblePaging || !nextUnavailable) setPagination({ path, pageSize, page: page + 1 });
            }}
          >
            Next
          </button>
        </div>
      )}
    </section>
  );
}

export function VersionedRemoval({
  api,
  path,
  version,
  title,
  explanation,
  onSuccess,
  submit = 'Delete',
}: {
  api: Api;
  path: VersionedDeletePath;
  version: string;
  title: string;
  explanation: string;
  onSuccess: () => void;
  submit?: string;
}) {
  return (
    <ActionForm
      title={title}
      submit={submit}
      destructive
      onSuccess={onSuccess}
      onSubmit={() => remove(api, path, { version })}
    >
      <p>{explanation}</p>
      <Field label={`Confirm: ${title}`}>
        <input type="checkbox" required />
      </Field>
    </ActionForm>
  );
}

export const text = (form: FormData, key: string) =>
  String(form.get(key) || '');
export const number = (form: FormData, key: string) => Number(text(form, key));
export const optional = (form: FormData, key: string) =>
  text(form, key) || null;
export const date = (value: string) => new Date(value).toLocaleString();
export const amount = (value: number) =>
  value.toLocaleString(undefined, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
export const today = () => new Date().toISOString().slice(0, 10);
