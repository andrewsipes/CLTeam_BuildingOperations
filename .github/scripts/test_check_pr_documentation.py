import tempfile
import unittest
from pathlib import Path

from check_pr_documentation import check_documentation


class CheckDocumentationTests(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.root = Path(workspace.name).resolve()
        self.spec = "docs/specs/example.md"
        self.adr = "docs/adr/001-example.md"
        for name in (self.spec, self.adr):
            path = self.root / name
            path.parent.mkdir(parents=True)
            path.touch()

    def check(self, body):
        return check_documentation(body, "example/repo", self.root)

    def section(self, content):
        return f"## Spec and architecture impact (required)\n\n{content}"

    def test_accepts_existing_repository_links_with_explanation(self):
        result = self.check(self.section(
            f"- [Spec](./{self.spec}#contract): updated the response contract.\n"
            f"- [ADR](https://github.com/example/repo/blob/topic/{self.adr}): unchanged."
        ))
        self.assertEqual([], result)

    def test_accepts_reason_when_no_docs_apply(self):
        self.assertEqual([], self.check(self.section(
            "Not applicable: fixes a typo in the contributing instructions."
        )))

    def test_rejects_missing_or_placeholder_assessment(self):
        for body in (
            "## Summary\nChanges a contract.",
            self.section("<!-- Link specs or say Not applicable: reason. -->"),
            self.section("Not applicable:"),
            self.section("Not applicable: <reason>"),
            self.section("Not applicable:\nUnrelated text on another line."),
            self.section("Not applicable:\n## Validation\nTests passed."),
            self.section(f"[Spec]({self.spec})"),
            self.section(f"```md\n[Spec]({self.spec}): updated.\n```"),
            f"```md\n{self.section('Not applicable: example')}\n```",
            self.section("Not applicable: only docs.") + "\n" + self.section("Duplicate."),
        ):
            with self.subTest(body=body):
                self.assertTrue(self.check(body))

    def test_rejects_any_missing_document_even_with_valid_link(self):
        result = self.check(self.section(
            f"[Spec]({self.spec}) and [ADR](docs/adr/missing.md): updated."
        ))
        self.assertIn("docs/adr/missing.md", result[0])

    def test_external_link_cannot_satisfy_repository_evidence(self):
        self.assertTrue(self.check(self.section(
            f"[Other repo](https://github.com/other/repo/blob/main/{self.spec}): updated."
        )))

    def test_link_cannot_escape_documentation_scope(self):
        self.assertTrue(self.check(self.section(
            f"[Spec](docs/specs/../adr/{Path(self.adr).name}): updated."
        )))


if __name__ == "__main__":
    unittest.main()
