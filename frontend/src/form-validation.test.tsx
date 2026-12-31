import React from "react";
import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { ApiError } from "./api";
import { ActionForm, Field } from "./ui";

test.each([
  [" ", "valid@example.invalid", "+12025550100", "Name", "Enter a value."],
  ["Name", "invalid", "+12025550100", "Email", "Enter a valid email address."],
  [
    "Name",
    "valid@example.invalid",
    "letters-only",
    "Phone",
    "Enter a valid phone number.",
  ],
  [
    "123456",
    "valid@example.invalid",
    "+12025550100",
    "Name",
    "Use at most 5 characters.",
  ],
])(
  "shared controls reject invalid input before a request (%s, %s, %s)",
  async (name, email, phone, label, error) => {
    const submit = vi.fn();
    render(
      <ActionForm title="Contact" onSubmit={submit}>
        <Field label="Name" errorKey="displayName">
          <input name="name" required maxLength={5} defaultValue={name} />
        </Field>
        <Field label="Email">
          <input name="email" type="email" required defaultValue={email} />
        </Field>
        <Field label="Phone">
          <input name="phone" type="tel" required defaultValue={phone} />
        </Field>
      </ActionForm>,
    );
    fireEvent.submit(screen.getByRole("form"));
    await waitFor(() => expect(screen.getByLabelText(label)).toHaveFocus());
    expect(
      within(screen.getByLabelText(label).closest("label")!).getByText(error),
    ).toBeVisible();
    expect(submit).not.toHaveBeenCalled();
    expect(screen.getByLabelText("Name")).toHaveValue(name);
  },
);

test.each([
  ["-1", "Enter a value between 0 and 100."],
  ["101", "Enter a value between 0 and 100."],
  ["1.001", "Enter a value in increments of 0.01."],
])("numeric validation catches %s without sending it", async (value, error) => {
  const submit = vi.fn();
  render(
    <ActionForm title="Amount" onSubmit={submit}>
      <Field label="Amount">
        <input
          name="amount"
          type="number"
          min="0"
          max="100"
          step="0.01"
          defaultValue={value}
          required
        />
      </Field>
    </ActionForm>,
  );
  fireEvent.submit(screen.getByRole("form"));
  expect(await screen.findByText(error)).toBeVisible();
  expect(submit).not.toHaveBeenCalled();
});

test.each([
  ["ab", "Use at least 3 characters."],
  ["a1b", "Enter a value in the required format."],
])("declared lengths and patterns reject %s", async (value, error) => {
  const submit = vi.fn();
  render(
    <ActionForm title="Pattern" onSubmit={submit}>
      <Field label="Code">
        <input
          name="code"
          minLength={3}
          pattern="[a-z]+"
          defaultValue={value}
        />
      </Field>
    </ActionForm>,
  );
  fireEvent.submit(screen.getByRole("form"));
  expect(await screen.findByText(error)).toBeVisible();
  expect(submit).not.toHaveBeenCalled();
});

test("declared date bounds preserve drafts and allow correction", async () => {
  const submit = vi.fn().mockResolvedValue(undefined);
  render(
    <ActionForm title="Choose a date" onSubmit={submit}>
      <Field label="Date">
        <input
          name="date"
          type="date"
          min="2026-01-01"
          max="2026-12-31"
          defaultValue="2025-12-31"
        />
      </Field>
    </ActionForm>,
  );
  fireEvent.submit(screen.getByRole("form"));
  expect(
    await screen.findByText("Enter a value between 2026-01-01 and 2026-12-31."),
  ).toBeVisible();
  expect(submit).not.toHaveBeenCalled();
  fireEvent.change(screen.getByLabelText("Date"), {
    target: { value: "2026-12-31" },
  });
  fireEvent.submit(screen.getByRole("form"));
  await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
});

test("a failed multipart submission retains its selected file for retry", async () => {
  const submit = vi
    .fn()
    .mockRejectedValueOnce(new ApiError(400, "Synthetic upload rejected."))
    .mockResolvedValueOnce(undefined);
  render(
    <ActionForm title="Upload" onSubmit={submit}>
      <Field label="Document">
        <input name="file" type="file" required />
      </Field>
    </ActionForm>,
  );
  const file = new File(["synthetic bytes"], "synthetic.pdf", {
    type: "application/pdf",
  });
  const input = screen.getByLabelText<HTMLInputElement>("Document");
  fireEvent.change(input, { target: { files: [file] } });
  fireEvent.submit(screen.getByRole("form"));
  expect(await screen.findByRole("alert")).toHaveTextContent(
    "Synthetic upload rejected.",
  );
  expect(input.files?.[0]).toBe(file);
  fireEvent.submit(screen.getByRole("form"));
  await waitFor(() => expect(submit).toHaveBeenCalledTimes(2));
  expect(input.files?.[0]).toBe(file);
});

test("a required radio group accepts a checked alternative", async () => {
  const submit = vi.fn().mockResolvedValue(undefined);
  render(
    <ActionForm title="Choice" onSubmit={submit}>
      <Field label="First">
        <input name="choice" type="radio" value="first" required />
      </Field>
      <Field label="Second">
        <input name="choice" type="radio" value="second" defaultChecked />
      </Field>
    </ActionForm>,
  );
  fireEvent.submit(screen.getByRole("form"));
  await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
});

test("an unnamed destructive confirmation still blocks the write", async () => {
  const submit = vi.fn().mockResolvedValue(undefined);
  render(
    <ActionForm title="Delete confirmation" onSubmit={submit} destructive>
      <Field label="Confirm deletion">
        <input type="checkbox" required />
      </Field>
    </ActionForm>,
  );
  fireEvent.submit(screen.getByRole("form"));
  await waitFor(() =>
    expect(screen.getByLabelText("Confirm deletion")).toHaveFocus(),
  );
  expect(submit).not.toHaveBeenCalled();
  fireEvent.click(screen.getByLabelText("Confirm deletion"));
  fireEvent.submit(screen.getByRole("form"));
  await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
});

test("email acceptance follows .NET rather than HTML's stricter domain grammar", async () => {
  const submit = vi.fn().mockResolvedValue(undefined);
  render(
    <ActionForm title="Email" onSubmit={submit}>
      <Field label="Email">
        <input
          name="email"
          type="email"
          defaultValue="synthetic name@not a hostname"
        />
      </Field>
    </ActionForm>,
  );
  fireEvent.submit(screen.getByRole("form"));
  await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
});

test("nested errors preserve indexes, known prefixes and unmapped feedback", async () => {
  const submit = vi.fn().mockRejectedValue(
    new ApiError(400, "Check the request.", undefined, {
      "$.Expenses[1].Name": ["Use at most 120 characters."],
      "request.Email": ["Enter a valid email address."],
      "Expenses[7].Name": ["A removed expense is invalid."],
    }),
  );
  render(
    <ActionForm title="Nested request" onSubmit={submit}>
      <Field label="Name">
        <input name="name" defaultValue="Contact" />
      </Field>
      <Field label="First expense" errorKey="expenses[0].name">
        <input name="first" defaultValue="First" />
      </Field>
      <Field label="Second expense" errorKey="expenses[1].name">
        <input name="second" defaultValue="Second" />
      </Field>
      <Field label="Email">
        <input name="email" defaultValue="email" />
      </Field>
    </ActionForm>,
  );
  fireEvent.submit(screen.getByRole("form"));
  await waitFor(() =>
    expect(screen.getByLabelText("Second expense")).toHaveFocus(),
  );
  expect(screen.getByLabelText("First expense")).not.toHaveAttribute(
    "aria-invalid",
  );
  expect(screen.getByLabelText("Name")).not.toHaveAttribute("aria-invalid");
  expect(screen.getByLabelText("Email")).toHaveAttribute(
    "aria-invalid",
    "true",
  );
  expect(screen.getByRole("alert")).toHaveTextContent(
    "A removed expense is invalid.",
  );
});

test("correction preserves drafts, skips disabled controls, and keeps pending duplicate protection", async () => {
  const pending = Promise.withResolvers<void>();
  const submit = vi.fn().mockImplementation(() => pending.promise);
  render(
    <ActionForm title="Retry" onSubmit={submit}>
      <Field label="Required">
        <input name="required" required />
      </Field>
      <Field label="Disabled">
        <input name="disabled" required disabled />
      </Field>
    </ActionForm>,
  );
  fireEvent.submit(screen.getByRole("form"));
  await screen.findByText("Enter a value.");
  fireEvent.change(screen.getByLabelText("Required"), {
    target: { value: "Corrected draft" },
  });
  fireEvent.submit(screen.getByRole("form"));
  fireEvent.submit(screen.getByRole("form"));
  await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
  expect(screen.getByRole("button")).toBeDisabled();
  expect(screen.getByLabelText("Required")).toHaveValue("Corrected draft");
  await act(async () => {
    pending.resolve();
  });
  expect(await screen.findByText("Completed successfully.")).toBeVisible();
});

test.each(["123 ext. 456", "+1 (202) 555-0100 x123", "１２３４５"])(
  "phone %s remains compatible with .NET validation",
  async (phone) => {
    const submit = vi.fn().mockResolvedValue(undefined);
    render(
      <ActionForm title="Phone" onSubmit={submit}>
        <Field label="Phone">
          <input name="phone" type="tel" defaultValue={phone} />
        </Field>
      </ActionForm>,
    );
    fireEvent.submit(screen.getByRole("form"));
    await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
  },
);
