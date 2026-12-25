import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { isDeepStrictEqual } from 'node:util';
import { dirname, resolve as resolvePath } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const rootDirectory = fileURLToPath(new URL('../', import.meta.url));
const contractPath = 'docs/openapi/v1.json';
const weekTwoTransition = {
  title: 'Week 2 compatibility transition',
  description: 'These differences match the v0.1.0 to v0.2.0 transition documented in docs/architecture/api-conventions.md. This is not a backward-compatible contract.',
  baseline: 'aab77de6d2835ee912275f60838b47f1be38e484',
  contractSha256: '4f840269453aafe9544c9ba0a4554545b78b29f54b2fed4d7f78eb32c0ee8eca',
  diagnosticsSha256: '0ceb22c2862d9bc11331c6a3e7c4f9697d530bcb7f7d8b73585f515eb50e17bb',
};
const personContactsTransition = {
  title: 'M1-03 required-contact compatibility transition',
  description: 'These 27 differences are the engineer-requested required email/phone and person-edit version inputs documented in docs/specs/m1-identity-and-sessions.md and docs/architecture/api-conventions.md. This is not a backward-compatible contract; migrate consumers and data before rollout.',
  baseline: '1598640e81ad795a824719251175946ed148a1aa',
  contractSha256: '29ebd49cd9c61e71420eab1775e775d4daf144533f1e3f23b43b536590ded17d',
  diagnosticsSha256: 'a05ead23556f76edee3dbe76a7f00934bcaf03c1157f49c04bc16c004f3400a3',
};
const weekThreeTransition = {
  title: 'Week 3 M1-03 required-contact compatibility transition',
  description: 'These are the same 27 required-contact/version differences approved for M1-03, now pinned to the actual v0.2.0 Main baseline and Week 3 contract documented in docs/architecture/api-conventions.md. This is not a backward-compatible contract; consumer/data migration and human release review remain required.',
  baseline: 'd6d2cd42d320769a2423d2a514f62be58f082e39',
  contractSha256: '5c32450225a4cc68a13c95e66b5103c6a58974c0c1cbb2caf50c248515edc48d',
  diagnosticsSha256: 'a05ead23556f76edee3dbe76a7f00934bcaf03c1157f49c04bc16c004f3400a3',
};
const selectedBillingTransition = {
  title: 'Selected M5 prerequisite required-input compatibility transition',
  description: 'The engineer approved required meter installation/measurement and reading-period inputs with project callers updated, rather than a legacy-create path. Due date now permits null to select configured building terms. These exact 18 diagnostics remain visible; this is not a backward-compatible contract. Manager payment metadata is additionally role-required at runtime, as documented in docs/specs/m5-utilities-and-billing.md and docs/architecture/api-conventions.md. Consumer migration and human rollout review remain required.',
  baseline: '4387f3782a04c9d85108df7ab8f90b3cac0252c6',
  contractSha256: 'f44e3051b253a52e4342ddc86fbe26d6fe80bee80ee609dca53a84b0a13ba4b7',
  diagnosticsSha256: 'da6d6fc8da2aaea70ea09a7c72a100f278f7ad6a8003944a782fb2e5d56831cf',
};
const conventionsPath = 'docs/architecture/api-conventions.md';
const methods = new Set(['get', 'post', 'put', 'patch', 'delete', 'head', 'options', 'trace']);
const topics = [
  ['URI naming and versioning', 'backend/Shared/ApiContract.cs', 'backend.Tests/ApiContractTests.cs'],
  ['Pagination', 'backend/Shared/Errors.cs', 'backend.Tests/ApiTests.cs'],
  ['Filters and sorting', 'backend/Modules/Maintenance/WorkOrdersController.cs', 'backend.Tests/ApiTests.cs'],
  ['Error responses', 'backend/Shared/Errors.cs', 'backend.Tests/ApiTests.cs'],
  ['ETags', 'backend/Shared/MutationRequests.cs', 'backend.Tests/LifecycleTests.cs'],
  ['Idempotency headers', 'backend/Modules/Billing/BillingController.cs', 'backend.Tests/ApiTests.cs'],
  ['Date formats', 'backend/Shared/Entities.cs', 'scripts/api-conventions.test.mjs'],
  ['Money formats', 'backend/Modules/Billing/BillingCalculator.cs', 'backend.Tests/DomainTests.cs'],
];

function reference(document, ref) {
  if (!ref.startsWith('#/')) throw new Error(`Only local OpenAPI references are supported: ${ref}`);
  const result = ref.slice(2).split('/').reduce((value, key) =>
    value?.[key.replaceAll('~1', '/').replaceAll('~0', '~')], document);
  if (result === undefined) throw new Error(`Unresolved OpenAPI reference: ${ref}`);
  return result;
}

function dereference(document, node) {
  const seen = new Set();
  while (node?.$ref) {
    if (seen.has(node.$ref)) throw new Error(`Circular OpenAPI alias: ${node.$ref}`);
    seen.add(node.$ref);
    // Sibling constraints must not disappear behind a resolved reference.
    const { $ref, ...siblings } = node;
    const target = reference(document, $ref);
    node = Object.keys(siblings).length ? { ...target, ...siblings } : target;
  }
  return node;
}

function validateReferences(document, node = document) {
  if (!node || typeof node !== 'object') return;
  if (node.$ref) dereference(document, node);
  for (const value of Object.values(node)) validateReferences(document, value);
}

function operations(document) {
  if (!/^3\./.test(document.openapi ?? '') || !document.paths || typeof document.paths !== 'object')
    throw new Error('Expected an OpenAPI 3 document with paths.');
  validateReferences(document);
  return Object.entries(document.paths).flatMap(([path, value]) => {
    const item = dereference(document, value);
    return Object.entries(item).filter(([method]) => methods.has(method)).map(([method, operation]) => ({
      path, method, operation, parameters: [...(item.parameters ?? []), ...(operation.parameters ?? [])],
      key: `${method.toUpperCase()} ${path}`,
    }));
  });
}

function contentGaps(document, entries) {
  return entries.flatMap(({ operation, key }) => {
    if (!operation.responses || Object.keys(operation.responses).length === 0)
      throw new Error(`${key}: missing response declarations.`);
    return Object.entries(operation.responses).filter(([status, value]) => {
      const response = dereference(document, value);
      return /^2\d\d$/.test(status) && !['204', '205'].includes(status) &&
        (!response.content || Object.keys(response.content).length === 0 ||
          Object.values(response.content).some(media => media.schema === undefined));
    }).map(([status]) => `${key} (${status})`);
  }).sort();
}

function wireType(schema, expected) {
  const types = [schema?.type].flat().filter(Boolean).sort();
  return isDeepStrictEqual(types, [expected]) ||
    ['integer', 'number'].includes(expected) && isDeepStrictEqual(types, [expected, 'string'].sort());
}

function policyErrors(document, entries) {
  const errors = [];
  const unsupported = /^(etag|if-match|if-none-match|idempotency-key)$/i;
  for (const { path, operation, parameters, key } of entries) {
    if (!['/health/live', '/health/ready'].includes(path) &&
        !/^\/api\/v[1-9]\d*(?:\/(?:[a-z][a-z0-9]*(?:-[a-z0-9]+)*|\{[a-z][a-zA-Z0-9]*\}))*(?:\.csv)?$/.test(path))
      errors.push(`${key}: use versioned, lowercase kebab-case resource paths.`);
    for (const value of parameters) {
      const parameter = dereference(document, value);
      if (parameter.in === 'header' && unsupported.test(parameter.name))
        errors.push(`${key}: ${parameter.name} contradicts the documented unsupported-header policy.`);
      if (parameter.in === 'query' && ['page', 'pageSize'].includes(parameter.name)) {
        const schema = dereference(document, parameter.schema);
        const expected = parameter.name === 'page' ? 1 : 25;
        if (!wireType(schema, 'integer') || schema.default !== expected)
          errors.push(`${key}: ${parameter.name} must declare integer default ${expected}.`);
      }
    }
    for (const [status, value] of Object.entries(operation.responses ?? {})) {
      const response = dereference(document, value);
      if (['204', '205'].includes(status) && Object.keys(response.content ?? {}).length)
        errors.push(`${key}: ${status} must not declare response content.`);
      for (const name of Object.keys(response.headers ?? {}))
        if (unsupported.test(name))
          errors.push(`${key}: ${name} contradicts the documented unsupported-header policy.`);
      if (status === '201') {
        const location = Object.entries(response.headers ?? {}).find(([name]) => name.toLowerCase() === 'location');
        if (!location || dereference(document, location[1]).required !== true)
          errors.push(`${key}: 201 must declare a required Location header.`);
      }
    }
  }
  for (const scheme of Object.values(document.components?.securitySchemes ?? {})) {
    const value = dereference(document, scheme);
    if (value.in === 'header' && unsupported.test(value.name))
      errors.push(`${value.name}: security scheme contradicts the unsupported-header policy.`);
  }
  const formats = [
    ['ReadingRequest', 'date', 'string', 'date'],
    ['BillingRequest', 'from', 'string', 'date'],
    ['BillingRequest', 'until', 'string', 'date'],
    ['AnnouncementRequest', 'publishAt', 'string', 'date-time'],
    ['AnnouncementRequest', 'expiresAt', 'string', 'date-time'],
    ['PaymentRequest', 'amount', 'number'],
  ];
  for (const [name, field, type, format] of formats) {
    const schema = dereference(document, document.components?.schemas?.[name]);
    const property = dereference(document, schema?.properties?.[field]);
    if (!wireType(property, type) || (format && property.format !== format))
      errors.push(`${name}.${field}: expected documented ${type}${format ? `/${format}` : ''} wire format.`);
  }
  for (const [name, value] of Object.entries(document.components?.schemas ?? {})) {
    if (!/^PageOf/.test(name)) continue;
    const schema = dereference(document, value);
    const fields = schema.properties ?? {};
    if (!wireType(dereference(document, fields.items), 'array') ||
        ['pageNumber', 'pageSize', 'total'].some(field => !wireType(dereference(document, fields[field]), 'integer')))
      errors.push(`${name}: paginated responses must declare items, pageNumber, pageSize, and total.`);
  }
  return errors;
}

const mapKeywords = new Set(['properties', 'patternProperties', 'dependentSchemas', '$defs', 'definitions',
  'schemas', 'paths', 'headers', 'responses', 'content', 'securitySchemes', 'callbacks', 'links', 'encoding']);
const dataKeywords = new Set(['default', 'const', 'enum', 'security']);

function structural(value, preserveKeys = false) {
  if (Array.isArray(value)) return value.map(child => structural(child));
  if (!value || typeof value !== 'object') return value;
  return Object.fromEntries(Object.entries(value)
    .filter(([key]) => preserveKeys || !['description', 'title', 'example', 'examples', 'deprecated', 'externalDocs'].includes(key))
    .map(([key, child]) => [key, !preserveKeys && dataKeywords.has(key) ? child : structural(child, !preserveKeys && mapKeywords.has(key))]));
}

export function compatibilityErrors(before, after) {
  const oldEntries = operations(before);
  const current = new Map(operations(after).map(entry => [entry.key, entry]));
  const errors = [];
  const add = (where, message) => errors.push(`${where}: compatibility review required: ${message}.`);
  function schema(oldValue, newValue, direction, where, visited = new Map()) {
    if (oldValue === undefined) return; // Previously unknown metadata is not a known wire contract.
    if (newValue === undefined) { add(where, 'removed schema'); return; }
    const partners = visited.get(oldValue) ?? new Set();
    if (partners.has(newValue)) return;
    partners.add(newValue);
    visited.set(oldValue, partners);
    const oldSchema = dereference(before, oldValue);
    const newSchema = dereference(after, newValue);
    if (typeof oldSchema !== 'object' || typeof newSchema !== 'object') {
      if (oldSchema !== newSchema) add(where, 'changed boolean schema');
      return;
    }
    const oldTypes = [oldSchema.type].flat().filter(Boolean).sort();
    const newTypes = [newSchema.type].flat().filter(Boolean).sort();
    if (!isDeepStrictEqual(oldTypes, newTypes)) add(where, 'changed schema type/nullability');
    for (const keyword of ['format', 'default', 'minimum', 'maximum', 'exclusiveMinimum', 'exclusiveMaximum',
      'multipleOf', 'minLength', 'maxLength', 'pattern', 'minItems', 'maxItems', 'uniqueItems',
      'minProperties', 'maxProperties', 'readOnly', 'writeOnly', 'nullable', 'const']) {
      if (!isDeepStrictEqual(oldSchema[keyword], newSchema[keyword])) add(where, `changed ${keyword}`);
    }
    const oldEnum = oldSchema.enum?.map(value => JSON.stringify(value)).sort();
    const newEnum = newSchema.enum?.map(value => JSON.stringify(value)).sort();
    if (!isDeepStrictEqual(oldEnum, newEnum)) add(where, 'changed enum domain');
    if (direction === 'request') {
      for (const field of newSchema.required ?? [])
        if (!(oldSchema.required ?? []).includes(field)) add(`${where}.${field}`, 'new required input');
    } else {
      for (const field of oldSchema.required ?? [])
        if (!(newSchema.required ?? []).includes(field)) add(`${where}.${field}`, 'response is no longer guaranteed');
    }
    for (const [name, value] of Object.entries(oldSchema.properties ?? {})) {
      if (!Object.hasOwn(newSchema.properties ?? {}, name)) add(`${where}.${name}`, 'removed property');
      else schema(value, newSchema.properties[name], direction, `${where}.${name}`, visited);
    }
    if (oldSchema.items !== undefined) schema(oldSchema.items, newSchema.items, direction, `${where}[]`, visited);
    for (const keyword of ['allOf', 'anyOf', 'oneOf', 'prefixItems']) {
      const oldParts = oldSchema[keyword];
      const newParts = newSchema[keyword];
      if (Array.isArray(oldParts) && Array.isArray(newParts) && oldParts.length === newParts.length)
        oldParts.forEach((part, index) => schema(part, newParts[index], direction, `${where}.${keyword}[${index}]`, visited));
      else if (!isDeepStrictEqual(structural(oldParts), structural(newParts)))
        add(where, `changed ${keyword} (manual schema review needed)`);
    }
    for (const keyword of ['not', 'if', 'then', 'else']) {
      if (oldSchema[keyword] !== undefined && newSchema[keyword] !== undefined)
        schema(oldSchema[keyword], newSchema[keyword], direction, `${where}.${keyword}`, visited);
      else if (!isDeepStrictEqual(structural(oldSchema[keyword]), structural(newSchema[keyword])))
        add(where, `changed ${keyword} (manual schema review needed)`);
    }
    const oldPatterns = oldSchema.patternProperties ?? {};
    const newPatterns = newSchema.patternProperties ?? {};
    if (!isDeepStrictEqual(Object.keys(oldPatterns).sort(), Object.keys(newPatterns).sort()))
      add(where, 'changed patternProperties (manual schema review needed)');
    for (const [pattern, value] of Object.entries(oldPatterns))
      if (Object.hasOwn(newPatterns, pattern))
        schema(value, newPatterns[pattern], direction, `${where}.${pattern}`, visited);
    if (typeof oldSchema.additionalProperties === 'object' && typeof newSchema.additionalProperties === 'object')
      schema(oldSchema.additionalProperties, newSchema.additionalProperties, direction, `${where}.*`, visited);
    else if (!isDeepStrictEqual(oldSchema.additionalProperties, newSchema.additionalProperties))
      add(where, 'changed additionalProperties');
  }
  function content(oldContent, newContent, direction, where) {
    for (const [media, oldMedia] of Object.entries(oldContent ?? {})) {
      if (!Object.hasOwn(newContent ?? {}, media)) add(where, `removed ${media} content`);
      else schema(oldMedia.schema, newContent[media].schema, direction, `${where} ${media}`);
    }
  }
  const parameterKey = parameter => `${parameter.in}:${parameter.in === 'header' ? parameter.name.toLowerCase() : parameter.name}`;
  for (const oldEntry of oldEntries) {
    const next = current.get(oldEntry.key);
    if (!next) { add(oldEntry.key, 'removed operation'); continue; }
    const oldOperation = oldEntry.operation;
    const newOperation = next.operation;
    const oldParameters = new Map(oldEntry.parameters.map(value => {
      const parameter = dereference(before, value);
      return [parameterKey(parameter), parameter];
    }));
    const newParameters = new Map(next.parameters.map(value => {
      const parameter = dereference(after, value);
      return [parameterKey(parameter), parameter];
    }));
    for (const [name, oldParameter] of oldParameters) {
      const parameter = newParameters.get(name);
      if (!parameter) add(`${oldEntry.key} ${name}`, 'removed parameter');
      else {
        if (parameter.required && !oldParameter.required) add(`${oldEntry.key} ${name}`, 'new required input');
        for (const keyword of ['style', 'explode', 'allowReserved', 'allowEmptyValue'])
          if (!isDeepStrictEqual(oldParameter[keyword], parameter[keyword]))
            add(`${oldEntry.key} ${name}`, `changed parameter ${keyword}`);
        schema(oldParameter.schema, parameter.schema, 'request', `${oldEntry.key} ${name}`);
      }
    }
    for (const [name, parameter] of newParameters)
      if (parameter.required && !oldParameters.has(name)) add(`${oldEntry.key} ${name}`, 'new required parameter');
    const oldBody = dereference(before, oldOperation.requestBody);
    const newBody = dereference(after, newOperation.requestBody);
    if (newBody?.required && !oldBody?.required) add(oldEntry.key, 'new required request body');
    if (oldBody && !newBody) add(oldEntry.key, 'removed request body');
    content(oldBody?.content, newBody?.content, 'request', `${oldEntry.key} request`);
    for (const [status, value] of Object.entries(oldOperation.responses ?? {})) {
      if (!Object.hasOwn(newOperation.responses ?? {}, status)) { add(oldEntry.key, `removed ${status} response`); continue; }
      const oldResponse = dereference(before, value);
      const newResponse = dereference(after, newOperation.responses[status]);
      content(oldResponse.content, newResponse.content, 'response', `${oldEntry.key} ${status}`);
      const headers = new Map(Object.entries(newResponse.headers ?? {}).map(([name, header]) => [name.toLowerCase(), header]));
      for (const [name, header] of Object.entries(oldResponse.headers ?? {})) {
        const nextHeader = headers.get(name.toLowerCase());
        if (!nextHeader) add(oldEntry.key, `removed ${status} ${name} header`);
        else {
          const oldHeader = dereference(before, header);
          const newHeader = dereference(after, nextHeader);
          if (oldHeader.required && !newHeader.required) add(oldEntry.key, `no longer guarantees ${status} ${name}`);
          schema(oldHeader.schema, newHeader.schema, 'response', `${oldEntry.key} ${status} ${name}`);
        }
      }
    }
    if (!isDeepStrictEqual(oldOperation.security ?? before.security ?? [], newOperation.security ?? after.security ?? []))
      add(oldEntry.key, 'changed authentication/security requirements');
  }
  for (const [name, scheme] of Object.entries(before.components?.securitySchemes ?? {})) {
    const next = after.components?.securitySchemes?.[name];
    if (!next || !isDeepStrictEqual(structural(dereference(before, scheme)), structural(dereference(after, next))))
      add(`Security scheme ${name}`, 'removed or changed security scheme definition');
  }
  return errors;
}

export function matchesReviewedTransition(review, revision, document, diagnostics) {
  const hash = value => createHash('sha256').update(JSON.stringify(value)).digest('hex');
  return revision === review.baseline &&
    hash(document) === review.contractSha256 &&
    hash([...diagnostics].sort()) === review.diagnosticsSha256;
}

export function inspectContract(document, baseline, revision) {
  const entries = operations(document);
  const gaps = contentGaps(document, entries);
  const oldGaps = new Set(baseline ? contentGaps(baseline, operations(baseline)) : []);
  const errors = policyErrors(document, entries);
  let reviewedCompatibility = [];
  let reviewedTransition;
  if (baseline) {
    errors.push(...gaps.filter(gap => !oldGaps.has(gap)).map(gap => `${gap}: new success-response metadata gap.`));
    const diagnostics = compatibilityErrors(baseline, document);
    reviewedTransition = [weekTwoTransition, personContactsTransition, weekThreeTransition, selectedBillingTransition].find(review =>
      matchesReviewedTransition(review, revision, document, diagnostics));
    if (reviewedTransition)
      reviewedCompatibility = diagnostics;
    else
      errors.push(...diagnostics);
  }
  return { operationCount: entries.length, gaps, errors, reviewedCompatibility, reviewedTransition };
}

export function documentationNeedsUpdate(before, after, changedPaths) {
  if (isDeepStrictEqual(structural(before), structural(after))) return false;
  return !changedPaths.some(path => path === conventionsPath ||
    /^docs\/specs\/.+\.md$/.test(path) && !['docs/specs/README.md', 'docs/specs/feature-spec-template.md'].includes(path));
}

export async function checkRepository({ root = rootDirectory, base, report } = {}) {
  const document = JSON.parse(await readFile(resolvePath(root, contractPath), 'utf8'));
  let baseline, revision;
  if (base) {
    revision = execFileSync('git', ['rev-parse', '--verify', '--end-of-options', `${base}^{commit}`],
      { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
    baseline = JSON.parse(execFileSync('git', ['show', `${revision}:${contractPath}`],
      { cwd: root, encoding: 'utf8', maxBuffer: 8 * 1024 * 1024, stdio: ['ignore', 'pipe', 'pipe'] }));
  }
  const result = inspectContract(document, baseline, revision);
  if (baseline) {
    const changedPaths = [
      execFileSync('git', ['diff', '--name-only', revision, '--', conventionsPath, 'docs/specs'],
        { cwd: root, encoding: 'utf8' }),
      execFileSync('git', ['ls-files', '--others', '--exclude-standard', '--', conventionsPath, 'docs/specs'],
        { cwd: root, encoding: 'utf8' }),
    ].join('\n').split(/\r?\n/);
    if (documentationNeedsUpdate(baseline, document, changedPaths))
      result.errors.push('API contract changed: update the conventions or affected feature spec in this change; an index-only edit is insufficient.');
  }
  const text = await readFile(resolvePath(root, conventionsPath), 'utf8');
  for (const [heading, ...paths] of topics) {
    if (!text.split(/\r?\n/).includes(`## ${heading}`)) result.errors.push(`Missing conventions section: ${heading}.`);
    for (const path of paths) await readFile(resolvePath(root, path));
  }
  for (const match of text.matchAll(/\[[^\]]*\]\(([^)#]+)(?:#[^)]*)?\)/g)) {
    if (!/^[a-z]+:/i.test(match[1]))
      await readFile(resolvePath(root, dirname(conventionsPath), match[1]));
  }
  const escape = value => value.replaceAll('|', '\\|').replaceAll('\n', ' ');
  const lines = [
    '# ARC-08 API conventions report', '',
    `Contract: ${contractPath}; operations: ${result.operationCount}.`,
    `Compatibility baseline: ${revision ?? 'not supplied; compatibility NOT checked'}.`, '',
    'This is a declared-contract/evidence inventory, NOT proof that runtime tests ran or legacy gaps are complete.', '',
    '| ARC-08 topic | Documentation | Implementation | Existing test evidence |',
    '|---|---|---|---|',
    ...topics.map(([heading, source, tests]) =>
      `| ${heading} | ${conventionsPath} / ${heading} | ${source} | ${tests} (execution not inferred) |`),
    '', `## Success metadata gaps (${result.gaps.length})`, '',
    ...result.gaps.map(gap => `- ${escape(gap)}`),
    ...(result.gaps.length ? [] : ['None.']), '', `## Check failures (${result.errors.length})`, '',
    ...result.errors.map(error => `- ${escape(error)}`),
    ...(result.errors.length ? [] : ['None.']), '',
    ...(result.reviewedCompatibility.length ? [
      `## ${result.reviewedTransition.title} (${result.reviewedCompatibility.length} diagnostics)`, '',
      result.reviewedTransition.description, '',
      ...result.reviewedCompatibility.map(error => `- ${escape(error)}`), '',
    ] : []),
  ];
  if (report) {
    const destination = resolvePath(root, report);
    await mkdir(dirname(destination), { recursive: true });
    await writeFile(destination, lines.join('\n'), 'utf8');
  }
  return { ...result, baseline: revision };
}

export async function main(args) {
  const options = {};
  for (let index = 0; index < args.length; index += 2) {
    const name = args[index];
    const value = args[index + 1];
    if (!['--base', '--report'].includes(name) || !value || value.startsWith('--') || Object.hasOwn(options, name.slice(2)))
      throw new Error('Usage: node scripts/check-api-conventions.mjs [--base <revision>] [--report <path>]');
    options[name.slice(2)] = value;
  }
  const result = await checkRepository(options);
  console.log(`ARC-08: ${result.operationCount} operations; ${result.gaps.length} existing/unresolved success metadata gaps.`);
  console.log(`Compatibility: ${result.baseline ?? 'NOT checked (no --base supplied)'}. Runtime test execution is not inferred.`);
  if (result.reviewedCompatibility.length)
    console.log(`${result.reviewedTransition.title}: ${result.reviewedCompatibility.length} known differences; see the report for details.`);
  for (const error of result.errors) console.error(error);
  if (result.errors.length) process.exitCode = 1;
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolvePath(process.argv[1])).href) {
  main(process.argv.slice(2)).catch(error => {
    console.error(`ARC-08 check failed: ${error.message}`);
    process.exitCode = 1;
  });
}
