import type { FieldErrors } from "./api";
import { validationMessages } from "./generated/validation-messages";

type Control = HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement;

export function fieldPath(value: string) {
  return value
    .replace(/^\$\.?/, "")
    .replace(/\[(\d+)\]/g, ".$1")
    .toLowerCase();
}

function message(key: keyof typeof validationMessages, ...bounds: string[]) {
  return validationMessages[key].replace(
    /\{([12])\}/g,
    (_, position: string) => {
      const bound = bounds[Number(position) - 1];
      if (bound === undefined)
        throw new Error(`Missing validation bound for ${key}.`);
      return bound;
    },
  );
}

function controls(form: HTMLFormElement): Control[] {
  return Array.from(form.elements).filter(
    (element): element is Control =>
      element instanceof HTMLInputElement ||
      element instanceof HTMLSelectElement ||
      element instanceof HTMLTextAreaElement,
  );
}

function keyFor(control: Control) {
  return (
    control.closest<HTMLElement>("[data-field-key]")?.dataset.fieldKey ||
    control.name
  );
}

const whitespace = "[\\u0009-\\u000d\\u0085\\p{Z}]";
const digit = (value: string) => /^\p{Nd}$/u.test(value);

function validPhone(value: string) {
  // Match .NET PhoneAttribute's extensions and Unicode digits, not a stricter telephone format.
  let number = value
    .replaceAll("+", "")
    .replace(new RegExp(`${whitespace}+$`, "u"), "");
  for (const suffix of ["ext.", "ext", "x"]) {
    const index = number.toLowerCase().lastIndexOf(suffix);
    if (index < 0) continue;
    const extension = number
      .slice(index + suffix.length)
      .replace(new RegExp(`^${whitespace}+`, "u"), "");
    if (extension && extension.split("").every(digit)) {
      number = number.slice(0, index);
      break;
    }
  }
  return (
    number.split("").some(digit) &&
    number
      .split("")
      .every(
        (character) =>
          digit(character) ||
          new RegExp(`^${whitespace}$`, "u").test(character) ||
          "-.()".includes(character),
      )
  );
}

function controlError(control: Control): string | undefined {
  const value = control.value;
  const input = control instanceof HTMLInputElement ? control : undefined;
  if (input?.validity.badInput) return message("invalid");
  if (
    control.required &&
    (input?.type === "checkbox" || input?.type === "radio"
      ? input.validity.valueMissing
      : input?.type === "file"
        ? !input.files?.length
        : !value.trim())
  )
    return message("required");
  if (!value) return;
  const minimumLength = Number(control.getAttribute("minlength"));
  const maximumLength = control.getAttribute("maxlength");
  if (value.length < minimumLength)
    return message("minLength", String(minimumLength));
  if (maximumLength !== null && value.length > Number(maximumLength))
    return message("maxLength", maximumLength);
  if (input?.type === "email" && !/^[^@\r\n]+@[^@\r\n]+$/.test(value))
    return message("email");
  if (input?.type === "tel" && !validPhone(value)) return message("phone");
  if (control.validity.patternMismatch) return message("pattern");
  if (input) {
    const min = input.getAttribute("min");
    const max = input.getAttribute("max");
    const numeric = input.type === "number";
    const actual = numeric ? Number(value) : value;
    if (numeric && !Number.isFinite(actual)) return message("invalid");
    const below =
      min !== null &&
      (numeric ? Number(actual) < Number(min) : String(actual) < min);
    const above =
      max !== null &&
      (numeric ? Number(actual) > Number(max) : String(actual) > max);
    if (below || above) {
      if (min !== null && max !== null) return message("range", min, max);
      return min !== null ? message("minimum", min) : message("maximum", max!);
    }
    if (input.validity.stepMismatch)
      return message("step", input.getAttribute("step") || "1");
    if (input.type !== "email" && input.validity.typeMismatch)
      return message("invalid");
  }
}

export function validateControls(form: HTMLFormElement): FieldErrors {
  const errors: Record<string, string[]> = {};
  for (const control of controls(form)) {
    const key = keyFor(control);
    if (!key || !control.willValidate) continue;
    const error = controlError(control);
    if (error) errors[key] = [error];
  }
  return errors;
}

export function resolveFieldErrors(
  errors: FieldErrors | undefined,
  form: HTMLFormElement | null,
): FieldErrors | undefined {
  if (!errors || !form) return errors;
  const keys = [
    ...new Set(controls(form).map(keyFor).filter(Boolean).map(fieldPath)),
  ];
  const result: Record<string, string[]> = {};
  for (const [key, values] of Object.entries(errors)) {
    const path = fieldPath(key);
    const unprefixed = path.replace(/^(request|body|input|model)\./, "");
    const target = keys.includes(path)
      ? path
      : keys.includes(unprefixed)
        ? unprefixed
        : path;
    result[target] = [...(result[target] || []), ...values];
  }
  return result;
}

export function unmappedMessages(
  errors: FieldErrors | undefined,
  form: HTMLFormElement | null,
): string[] {
  if (!errors || !form) return [];
  const keys = new Set(
    controls(form).map(keyFor).filter(Boolean).map(fieldPath),
  );
  return Object.entries(errors)
    .filter(([key]) => !keys.has(fieldPath(key)))
    .flatMap(([, values]) => values);
}
