import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';
import { compatibilityErrors, documentationNeedsUpdate, inspectContract, matchesReviewedTransition } from './check-api-conventions.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const script = join(root, 'scripts', 'check-api-conventions.mjs');
const ref = name => ({ $ref: `#/components/schemas/${name}` });
const response = schema => ({ description: 'Success', content: { 'application/json': { schema } } });

function document() {
  return {
    openapi: '3.1.1',
    paths: {
      '/api/v1/buildings': {
        get: {
          parameters: [
            { name: 'page', in: 'query', schema: { type: 'integer', default: 1 } },
            { name: 'pageSize', in: 'query', schema: { type: 'integer', default: 25 } },
          ],
          responses: { 200: response(ref('Building')) },
        },
        post: {
          requestBody: { required: true, content: { 'application/json': { schema: ref('BuildingRequest') } } },
          responses: {
            201: { ...response(ref('Building')), headers: { Location: { required: true, schema: { type: 'string' } } } },
          },
        },
      },
    },
    components: { schemas: {
      Building: { type: 'object', required: ['id'], properties: { id: { type: 'string', format: 'uuid' }, name: { type: 'string' } } },
      BuildingRequest: { type: 'object', required: ['name'], properties: { name: { type: 'string' } } },
      ReadingRequest: { type: 'object', properties: { date: { type: 'string', format: 'date' } } },
      BillingRequest: { type: 'object', properties: { from: { type: 'string', format: 'date' }, until: { type: 'string', format: 'date' } } },
      AnnouncementRequest: { type: 'object', properties: {
        publishAt: { type: 'string', format: 'date-time' }, expiresAt: { type: 'string', format: 'date-time' },
      } },
      PaymentRequest: { type: 'object', properties: { amount: { type: 'number' } } },
    } },
  };
}

test('unchanged contracts, descriptive changes, and additive optional fields remain compatible', () => {
  const before = document();
  const after = structuredClone(before);
  after.components.schemas.Building.description = 'Updated human guidance';
  after.components.schemas.Building.properties.name.example = 'Synthetic example';
  after.components.schemas.Building.properties.optional = { type: 'boolean' };
  after.components.schemas.BuildingRequest.properties.optional = { type: 'boolean' };
  assert.deepEqual(inspectContract(after, before).errors, []);
});

test('a reviewed transition matches only the pinned base, exact contract and exact diagnostics', () => {
  const current = document();
  const baseline = 'a'.repeat(40);
  const diagnostics = ['changed success status', 'changed enum'];
  const hash = value => createHash('sha256').update(JSON.stringify(value)).digest('hex');
  const review = {
    baseline,
    contractSha256: hash(current),
    diagnosticsSha256: hash([...diagnostics].sort()),
  };
  assert.equal(matchesReviewedTransition(review, baseline, current, diagnostics), true);
  assert.equal(matchesReviewedTransition(review, 'b'.repeat(40), current, diagnostics), false);
  assert.equal(matchesReviewedTransition(review, baseline, current, [...diagnostics, 'changed security']), false);
  current.components.schemas.BuildingRequest.properties.note = { type: 'string' };
  assert.equal(matchesReviewedTransition(review, baseline, current, diagnostics), false);
});

function personContactsDocuments(revision, currentRevision) {
  const contract = commit => JSON.parse(execFileSync('git', ['show', `${commit}:docs/openapi/v1.json`],
    { cwd: root, encoding: 'utf8', maxBuffer: 8 * 1024 * 1024 }));
  return { before: contract(revision), current: contract(currentRevision) };
}

test('selected M5 transition retains its 18 diagnostics and rejects changed base, document and required inputs', async () => {
  const revision = '4387f3782a04c9d85108df7ab8f90b3cac0252c6';
  const before = JSON.parse(execFileSync('git', ['show', `${revision}:docs/openapi/v1.json`],
    { cwd: root, encoding: 'utf8', maxBuffer: 8 * 1024 * 1024 }));
  const current = JSON.parse(await readFile(join(root, 'docs', 'openapi', 'v1.json'), 'utf8'));
  const result = inspectContract(current, before, revision);
  assert.deepEqual(result.errors, []);
  assert.equal(result.reviewedCompatibility.length, 18);
  assert.deepEqual(result.reviewedCompatibility, compatibilityErrors(before, current));
  assert.deepEqual(result.gaps, inspectContract(current).gaps);
  assert.match(result.reviewedTransition.description, /not a backward-compatible contract/);
  assert.equal(inspectContract(current, before, 'a'.repeat(40)).reviewedCompatibility.length, 0);
  for (const change of [
    d => { d.info.description = 'Unreviewed contract'; },
    d => { d.components.schemas.MeterRequest.required.push('otherInput');
      d.components.schemas.MeterRequest.properties.otherInput = { type: 'string' }; },
    d => { d.paths['/api/v1/meters'].post.security = [{ Unreviewed: [] }]; },
  ]) {
    const changed = structuredClone(current);
    change(changed);
    const rejected = inspectContract(changed, before, revision);
    assert.equal(rejected.reviewedCompatibility.length, 0);
    assert.ok(rejected.errors.length >= 18);
  }
});

for (const [name, revision, currentRevision] of [
  ['M1-03', '1598640e81ad795a824719251175946ed148a1aa', 'b2f31cab71956d1bd5f33a02fce8fd7648d628d5'],
  ['Week 3 M1-03', 'd6d2cd42d320769a2423d2a514f62be58f082e39', 'b58ed9a8b3ca8b3a314b2ceeba3209e09b3a9a41'],
]) {
  test(`${name} transition retains all required-input diagnostics and legacy gaps for reporting`, () => {
    const { before, current } = personContactsDocuments(revision, currentRevision);
    const result = inspectContract(current, before, revision);
    assert.deepEqual(result.errors, []);
    assert.equal(result.reviewedCompatibility.length, 27);
    assert.deepEqual(result.reviewedCompatibility, compatibilityErrors(before, current));
    assert.deepEqual(result.gaps, inspectContract(current).gaps);
    assert.match(result.reviewedTransition.title, /M1-03/);
    assert.match(result.reviewedTransition.description, /not a backward-compatible contract/);
  });

  test(`${name} transition cannot approve a different base, contract, new required field or security change`, () => {
    const { before, current } = personContactsDocuments(revision, currentRevision);
    const differentBase = inspectContract(current, before, 'a'.repeat(40));
    assert.equal(differentBase.reviewedCompatibility.length, 0);
    assert.equal(differentBase.errors.length, 27);
    for (const [change, expected] of [
      [d => { d.info.description = 'Different document, same compatibility diagnostics'; }, /new required input/],
      [d => {
        d.paths['/api/v1/people'].post.parameters = [
          { name: 'newInput', in: 'query', required: true, schema: { type: 'string' } },
        ];
      }, /required parameter/],
      [d => { d.paths['/api/v1/people'].post.security = [{ DifferentSecurity: [] }]; }, /changed authentication\/security/],
    ]) {
      const changed = structuredClone(current);
      change(changed);
      const result = inspectContract(changed, before, revision);
      assert.equal(result.reviewedCompatibility.length, 0);
      assert.match(result.errors.join('\n'), /new required input/);
      assert.match(result.errors.join('\n'), expected);
      assert.ok(result.errors.length >= 27);
    }
  });
}

for (const [name, change, expected] of [
  ['removed operation', d => { delete d.paths['/api/v1/buildings'].get; }, /removed operation/],
  ['required input field', d => {
    d.components.schemas.BuildingRequest.properties.address = { type: 'string' };
    d.components.schemas.BuildingRequest.required.push('address');
  }, /new required input/],
  ['removed response property', d => { delete d.components.schemas.Building.properties.name; }, /removed property/],
  ['lost response guarantee', d => { d.components.schemas.Building.required = []; }, /no longer guaranteed/],
  ['changed referenced type', d => { d.components.schemas.Building.properties.name.type = 'number'; }, /schema type/],
  ['changed enum', d => { d.components.schemas.Building.properties.name.enum = ['A']; }, /enum domain/],
  ['added required parameter', d => {
    d.paths['/api/v1/buildings'].get.parameters.push({ name: 'buildingId', in: 'query', required: true, schema: { type: 'string' } });
  }, /required parameter/],
  ['removed parameter', d => { d.paths['/api/v1/buildings'].get.parameters.shift(); }, /removed parameter/],
  ['removed response media', d => { d.paths['/api/v1/buildings'].get.responses[200].content = {}; }, /removed application\/json/],
  ['changed success status', d => {
    d.paths['/api/v1/buildings'].get.responses[202] = d.paths['/api/v1/buildings'].get.responses[200];
    delete d.paths['/api/v1/buildings'].get.responses[200];
  }, /removed 200 response/],
  ['changed global security', d => { d.security = [{ Session: [] }]; }, /authentication\/security/],
  ['changed parameter serialization', d => { d.paths['/api/v1/buildings'].get.parameters[0].style = 'form'; }, /parameter style/],
  ['changed OpenAPI 3.0 nullability', d => { d.components.schemas.Building.properties.name.nullable = true; }, /changed nullable/],
  ['removed Location guarantee', d => { d.paths['/api/v1/buildings'].post.responses[201].headers.Location.required = false; }, /no longer guarantees/],
]) {
  test(`compatibility rejects ${name}`, () => {
    const before = document();
    const after = structuredClone(before);
    change(after);
    assert.match(compatibilityErrors(before, after).join('\n'), expected);
  });
}

test('recursive schemas terminate and still detect deep response changes', () => {
  const before = document();
  before.components.schemas.Building.properties.child = { ...ref('Building'), description: 'Recursive child' };
  const after = structuredClone(before);
  assert.deepEqual(compatibilityErrors(before, after), []);
  after.components.schemas.Building.properties.id.type = 'number';
  assert.match(compatibilityErrors(before, after).join('\n'), /schema type/);
});

test('composition references are checked without treating description-only edits as breaks', () => {
  const before = document();
  before.paths['/api/v1/buildings'].get.responses[200] = response({ allOf: [ref('Building')] });
  const after = structuredClone(before);
  after.components.schemas.Building.description = 'Clarified';
  assert.deepEqual(compatibilityErrors(before, after), []);
  after.components.schemas.Building.properties.id.format = 'byte';
  assert.match(compatibilityErrors(before, after).join('\n'), /changed format/);
});

test('referenced pattern-property schemas detect changes without flagging annotation-only edits', () => {
  const before = document();
  before.components.schemas.Building.patternProperties = { '^extra': ref('BuildingRequest') };
  const after = structuredClone(before);
  after.components.schemas.BuildingRequest.description = 'Clarification only';
  assert.deepEqual(compatibilityErrors(before, after), []);
  after.components.schemas.BuildingRequest.properties.name.type = 'number';
  assert.match(compatibilityErrors(before, after).join('\n'), /GET .*extra\.name.*schema type/);
});

test('request and response required fields are checked in the correct direction', () => {
  const before = document();
  const after = structuredClone(before);
  after.components.schemas.BuildingRequest.required = [];
  after.components.schemas.Building.required.push('name');
  assert.deepEqual(compatibilityErrors(before, after), []);
});

test('security scheme definitions are compared even when operation requirement names do not change', () => {
  const before = document();
  before.components.securitySchemes = { Session: { type: 'apiKey', in: 'cookie', name: 'session' } };
  before.security = [{ Session: [] }];
  const after = structuredClone(before);
  after.components.securitySchemes.Session.description = 'Clarified';
  assert.deepEqual(compatibilityErrors(before, after), []);
  after.components.securitySchemes.Session.name = 'different-session';
  assert.match(compatibilityErrors(before, after).join('\n'), /changed security scheme definition/);
});

test('actual .NET numeric-string schema unions and CSV export paths satisfy the policy', () => {
  const current = document();
  for (const parameter of current.paths['/api/v1/buildings'].get.parameters)
    parameter.schema.type = ['integer', 'string'];
  current.components.schemas.PaymentRequest.properties.amount.type = ['number', 'string'];
  current.components.schemas.PageOfBuilding = { type: 'object', properties: {
    items: { type: 'array' }, pageNumber: { type: ['integer', 'string'] },
    pageSize: { type: ['integer', 'string'] }, total: { type: ['integer', 'string'] },
  } };
  current.paths['/api/v1/buildings/{id}/work-orders.csv'] = { get: { responses: { 200: response({ type: 'string' }) } } };
  assert.deepEqual(inspectContract(current).errors, []);
  current.paths['/api/v1/buildings'].get.parameters[0].schema.type.push('boolean');
  assert.match(inspectContract(current).errors.join('\n'), /integer default 1/);
});

test('structural contract changes require same-change conventions or feature documentation, not an index edit', () => {
  const before = document();
  const after = structuredClone(before);
  after.components.schemas.Building.properties.optional = { type: 'string' };
  assert.equal(documentationNeedsUpdate(before, after, []), true);
  assert.equal(documentationNeedsUpdate(before, after, ['docs/specs/README.md']), true);
  assert.equal(documentationNeedsUpdate(before, after, ['docs/specs/feature-spec-template.md']), true);
  assert.equal(documentationNeedsUpdate(before, after, ['docs/architecture/api-conventions.md']), false);
  assert.equal(documentationNeedsUpdate(before, after, ['docs/specs/m2-properties-and-floor-maps.md']), false);
  before.components.schemas.Building.description = 'Description-only change';
  assert.equal(documentationNeedsUpdate(document(), before, []), false);
});

test('documentation drift checks retain real fields named title/description and default/enum data', () => {
  const before = document();
  before.components.schemas.Building.properties.description = { type: 'string' };
  before.components.schemas.Building.properties.title = { type: 'string' };
  for (const field of ['title', 'description']) {
    const after = structuredClone(before);
    after.components.schemas.Building.properties[field].type = 'number';
    assert.equal(documentationNeedsUpdate(before, after, []), true);
  }
  for (const keyword of ['default', 'const', 'enum']) {
    const after = structuredClone(before);
    before.components.schemas.Building.properties.title[keyword] = keyword === 'enum' ? [{ description: 'old' }] : { description: 'old' };
    after.components.schemas.Building.properties.title[keyword] = keyword === 'enum' ? [{ description: 'new' }] : { description: 'new' };
    assert.equal(documentationNeedsUpdate(before, after, []), true);
  }
});

test('annotation-only edits inside later array entries do not require documentation updates', () => {
  const before = document();
  const after = structuredClone(before);
  after.paths['/api/v1/buildings'].get.parameters[1].description = 'Clarified page size';
  assert.equal(documentationNeedsUpdate(before, after, []), false);
});

test('legacy gaps stay visible; new gaps and schema-less media fail; completing unknown metadata is allowed', () => {
  const before = document();
  before.paths['/api/v1/buildings'].get.responses[200] = { description: 'Legacy unknown body' };
  assert.equal(inspectContract(before, before).gaps.length, 1);
  assert.deepEqual(inspectContract(before, before).errors, []);
  assert.deepEqual(inspectContract(document(), before).errors, []);
  const after = structuredClone(before);
  after.paths['/api/v1/units'] = { get: { responses: { 200: { description: 'New unknown body' } } } };
  assert.match(inspectContract(after, before).errors.join('\n'), /new success-response metadata gap/);
  after.paths['/api/v1/units'].get.responses[200].content = { 'application/json': {} };
  assert.match(inspectContract(after, before).errors.join('\n'), /new success-response metadata gap/);
});

for (const [name, change, expected] of [
  ['unversioned routes', d => { d.paths['/buildings'] = d.paths['/api/v1/buildings']; }, /versioned/],
  ['uppercase resource names', d => { d.paths['/api/v1/Buildings'] = d.paths['/api/v1/buildings']; }, /kebab-case/],
  ['pagination default drift', d => { d.paths['/api/v1/buildings'].get.parameters[1].schema.default = 500; }, /integer default 25/],
  ['body on 204', d => { d.paths['/api/v1/buildings'].get.responses[204] = response({ type: 'string' }); }, /must not declare response content/],
  ['unsupported request header', d => {
    d.paths['/api/v1/buildings'].get.parameters.push({ in: 'header', name: 'if-match', schema: { type: 'string' } });
  }, /unsupported-header/],
  ['unsupported response header', d => {
    d.paths['/api/v1/buildings'].get.responses[200].headers = { ETag: { schema: { type: 'string' } } };
  }, /unsupported-header/],
  ['calendar date changed to timestamp', d => { d.components.schemas.ReadingRequest.properties.date.format = 'date-time'; }, /wire format/],
  ['money changed to string', d => { d.components.schemas.PaymentRequest.properties.amount.type = 'string'; }, /wire format/],
  ['page envelope drift', d => {
    d.components.schemas.PageOfBuilding = { type: 'object', properties: { items: { type: 'array' }, total: { type: 'integer' } } };
  }, /paginated responses/],
]) {
  test(`policy rejects ${name}`, () => {
    const current = document();
    change(current);
    assert.match(inspectContract(current).errors.join('\n'), expected);
  });
}

test('local references are validated and external references are never fetched', () => {
  const current = document();
  current.paths['/api/v1/buildings'].get.responses[200] = response(ref('Missing'));
  assert.throws(() => inspectContract(current), /Unresolved/);
  current.paths['/api/v1/buildings'].get.responses[200] = response({ $ref: 'https://example.test/schema' });
  assert.throws(() => inspectContract(current), /Only local/);
  current.paths['/api/v1/buildings'].get.responses[200] = response(ref('AliasA'));
  current.components.schemas.AliasA = ref('AliasB');
  current.components.schemas.AliasB = ref('AliasA');
  assert.throws(() => inspectContract(current), /Circular OpenAPI alias/);
  assert.throws(() => inspectContract({}), /Expected an OpenAPI 3/);
});

test('CLI reports repository coverage without modifying Git and rejects invalid arguments/baselines', async () => {
  const directory = await mkdtemp(join(tmpdir(), 'arc-08-'));
  try {
    const output = join(directory, 'report.md');
    const before = execFileSync('git', ['status', '--porcelain'], { cwd: root, encoding: 'utf8' });
    const checked = spawnSync(process.execPath, [script, '--base', 'origin/preview', '--report', output], { cwd: root, encoding: 'utf8' });
    assert.equal(checked.status, 0, checked.stderr);
    assert.match(await readFile(output, 'utf8'), /NOT proof that runtime tests ran/);
    assert.match(await readFile(output, 'utf8'), /Success metadata gaps/);
    assert.equal(execFileSync('git', ['status', '--porcelain'], { cwd: root, encoding: 'utf8' }), before);
    const unscoped = spawnSync(process.execPath, [script], { cwd: root, encoding: 'utf8' });
    assert.equal(unscoped.status, 0, unscoped.stderr);
    assert.match(unscoped.stdout, /NOT checked/);
    for (const args of [['--unknown'], ['--base'], ['--base', 'HEAD', '--base', 'HEAD'], ['--base', `missing-arc-08-${process.pid}`]]) {
      const failed = spawnSync(process.execPath, [script, ...args], { cwd: root, encoding: 'utf8' });
      assert.equal(failed.status, 1);
      assert.match(failed.stderr, /ARC-08 check failed/);
    }
    await writeFile(output, 'Existing directory is not a report file');
    const failedWrite = spawnSync(process.execPath, [script, '--report', directory], { cwd: root, encoding: 'utf8' });
    assert.equal(failedWrite.status, 1);
    assert.match(failedWrite.stderr, /ARC-08 check failed/);
  } finally {
    await rm(directory, { recursive: true, force: true });
  }
});
