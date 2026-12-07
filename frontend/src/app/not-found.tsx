import { RouteStatus } from "../route-status";

export default function NotFound() {
  return (
    <main>
      <RouteStatus status={404} />
    </main>
  );
}
