import { fireEvent, render, screen } from "@testing-library/react";
import { createWorkspaceCache } from "../workspace-cache";
import { WorkspaceLayoutContext } from "../workspace-layout";
import ErrorPage from "./error";

test("the 500 experience offers a retry and a way back to the workspace", () => {
  const cache = createWorkspaceCache();
  const clear = vi.spyOn(cache, "clear");
  const retry = vi.fn(() => expect(clear).toHaveBeenCalledOnce());
  render(
    <WorkspaceLayoutContext.Provider
      value={{ cache, setBadge: vi.fn(), clearSessionData: vi.fn() }}
    >
      <ErrorPage retry={retry} />
    </WorkspaceLayoutContext.Provider>,
  );
  expect(
    screen.getByRole("heading", { name: /500.*Something went wrong/ }),
  ).toBeVisible();
  expect(
    screen.getByRole("link", { name: "Return to overview" }),
  ).toHaveAttribute("href", "/dashboard");
  fireEvent.click(screen.getByRole("button", { name: "Try again" }));
  expect(retry).toHaveBeenCalledOnce();
});
