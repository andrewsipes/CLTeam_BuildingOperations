export function unitHref(buildingId: string, unitId: string) {
  return `/map/${encodeURIComponent(unitId)}?${new URLSearchParams({ buildingId })}`;
}
