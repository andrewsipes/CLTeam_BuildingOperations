import { fireEvent, render, screen } from "@testing-library/react";
import ErrorPage from "./error";

test("the 500 experience offers a retry and a way back to the workspace", () => {
  const reset = vi.fn();
  render(<ErrorPage reset={reset} />);
  expect(
    screen.getByRole("heading", { name: /500.*Something went wrong/ }),
  ).toBeVisible();
  expect(
    screen.getByRole("link", { name: "Return to overview" }),
  ).toHaveAttribute("href", "/dashboard");
  fireEvent.click(screen.getByRole("button", { name: "Try again" }));
  expect(reset).toHaveBeenCalledOnce();
});
