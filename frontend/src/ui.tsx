import React, { createContext, startTransition, useActionState, useContext, useEffect, useId, useRef, useState, type FormEvent,
} from 'react';
import { ApiError, type FieldErrors } from './api';
import { fieldPath, resolveFieldErrors, unmappedMessages, validateControls } from './form-validation';
import { Api } from './types';
import { readPage, remove, type PagedPath, type PageItem, type VersionedDeletePath,
} from './workspace-api';

export function ErrorMessage({
  error,
  details = [],
}: {
  error: unknown;
  details?: readonly string[];
}) {
  if (!error) return null;
  return (
    <div className="notice error" role="alert">
      {error instanceof Error ? error.message : "An unexpected error occurred."}
      {details
        .filter(
          (message) =>
            !(error instanceof Error && error.message.includes(message)),
        )
        .map((message, index) => (
          <p key={index}>{message}</p>
        ))}
      {error instanceof ApiError && error.traceId && (
        <details>
          <summary>Technical details</summary>
          <small>Reference: {error.traceId}</small>
        </details>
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

export function Field({
  label,
  children,
  errorKey,
}: {
  label: string;
  children: React.ReactNode;
  errorKey?: string;
}) {
  const errors = useContext(FormErrors);
  const id = useId();
  const control =
    React.isValidElement<{
      name?: string;
      "aria-invalid"?: boolean;
      "aria-describedby"?: string;
      "aria-labelledby"?: string;
    }>(children) &&
    (children.type === "input" ||
      children.type === "select" ||
      children.type === "textarea")
      ? children
      : null;
  const key = errorKey ?? (control ? control.props.name || id : undefined);
  const messages =
    key && errors
      ? Object.entries(errors).flatMap(([name, values]) =>
          fieldPath(name) === fieldPath(key) ? values : [],
        )
      : [];
  return (
    <label className="field" data-field-key={key}>
      <span id={`${id}-label`}>{label}</span>
      {control && messages.length > 0
        ? React.cloneElement(control, {
            "aria-invalid": true,
            "aria-labelledby":
              control.props["aria-labelledby"] ?? `${id}-label`,
            "aria-describedby": [control.props["aria-describedby"], id]
              .filter(Boolean)
              .join(" "),
          })
        : children}
      {messages.length > 0 && (
        <small id={id} className="field-error">
          {messages.join(" ")}
        </small>
      )}
    </label>
  );
}

type FormResult = {
  error?: unknown;
  fields?: FieldErrors;
  details?: readonly string[];
  saved?: boolean;
};

export function ActionForm<T>({
  title,
  children,
  onSubmit,
  submit = "Save",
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
  const nativeErrors = useRef<FieldErrors>({});
  const [edited, setEdited] = useState(false);
  function failure(error: unknown, errors: FieldErrors | undefined): FormResult {
    const fields = resolveFieldErrors(errors, form.current);
    return { error, fields, details: unmappedMessages(fields, form.current) };
  }
  const [result, dispatch, pending] = useActionState<FormResult, FormData>(
    async (_, data) => {
      try {
        const fields = { ...validate?.(data), ...nativeErrors.current };
        if (Object.keys(fields).length)
          return failure(new Error("Check the highlighted fields."), fields);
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
        return failure(error, fields);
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
    nativeErrors.current = validateControls(event.currentTarget);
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
        noValidate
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
              className={destructive ? "danger" : "primary"}
              type="submit"
              disabled={submitDisabled}
            >
              {pending ? "Working..." : submit}
            </button>
          </fieldset>
        </FormErrors.Provider>
        <ErrorMessage
          error={visible.error}
          details={visible.details}
        />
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
  query = '',
  label,
  emptyMessage = 'No records found.',
}: {
  api: Api;
  path: P;
  revision: number;
  children: (item: PageItem<P>) => React.ReactNode;
  columns?: string[];
  pageSize?: number;
  retainOnRefresh?: boolean;
  accessiblePaging?: boolean;
  query?: string;
  label?: string;
  emptyMessage?: string;
}) {
  const [pagination, setPagination] = useState({ api, path, query, pageSize, page: 1 });
  const [readAttempt, setReadAttempt] = useState(0);
  const page =
    pagination.api === api && pagination.path === path && pagination.query === query && pagination.pageSize === pageSize
      ? pagination.page
      : 1;
  if (pagination.api !== api || pagination.path !== path || pagination.query !== query || pagination.pageSize !== pageSize)
    setPagination({ api, path, query, pageSize, page });
  const { data, error, loading } = useLoad(
    () => readPage(api, path, page, pageSize, query),
    [api, path, page, pageSize, revision, readAttempt, query],
    retainOnRefresh &&
      (([oldApi, oldPath, oldPage, oldPageSize, , , oldQuery]) =>
        oldApi === api &&
        oldPath === path &&
        oldPage === page &&
        oldPageSize === pageSize && oldQuery === query),
  );
  const lastPage = data && Math.max(1, Math.ceil(data.total / pageSize));
  if (lastPage && page > lastPage) setPagination({ api, path, query, pageSize, page: lastPage });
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
      {loading && (!accessiblePaging || label) && <p role="status">{label ? `Loading ${label.toLowerCase()}...` : 'Loading...'}</p>}
      {data && (
        <>
          {columns ? (
            <div className={`table-scroll${label ? ' billing-records-scroll' : ''}`}
              role={label ? 'region' : undefined} aria-label={label ? `${label} records` : undefined} tabIndex={label ? 0 : undefined}>
              {data.items.length === 0 ? <p className="empty">{emptyMessage}</p> : <table>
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
              </table>}
            </div>
          ) : data.items.length === 0 ? <p className="empty">{emptyMessage}</p> : (
            <div className="cards">
              {data.items.map((item) => (
                <React.Fragment key={item.id}>{children(item)}</React.Fragment>
              ))}
            </div>
          )}
        </>
      )}
      {(data || accessiblePaging) && (
        <div className="pager" role={label ? 'group' : undefined} aria-label={label ? `${label} pages` : undefined}>
          <button
            type="button"
            disabled={!accessiblePaging && previousUnavailable}
            aria-disabled={accessiblePaging ? previousUnavailable : undefined}
            onClick={() => {
              if (!previousUnavailable) setPagination({ api, path, query, pageSize, page: page - 1 });
            }}
          >
            Previous
          </button>
          <span role={accessiblePaging ? "status" : undefined}>
            {accessiblePaging && loading ? "Loading..." : data && `Page ${page} · ${data.total} records`}
          </span>
          <button
            type="button"
            disabled={!accessiblePaging && nextUnavailable}
            aria-disabled={accessiblePaging ? nextUnavailable : undefined}
            onClick={() => {
              if (!nextUnavailable) setPagination({ api, path, query, pageSize, page: page + 1 });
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
