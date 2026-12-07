export function isWorkOrderId(value: unknown): value is string {
  return typeof value === 'string' &&
    /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value);
}

export function workOrdersHref(buildingId: string, workOrderId?: string) {
  const path = workOrderId ? `/work-orders/${encodeURIComponent(workOrderId)}` : '/work-orders';
  return buildingId ? `${path}?${new URLSearchParams({ buildingId })}` : path;
}
