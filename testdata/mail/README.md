# Mail fixtures (synthetic)

All names, domains (`*.example`, RFC 2606) and message ids are invented. Bodies carry `zx-body-canary-NN` markers so
the body-leak scan test can prove no body text reaches the store, the audit log or console output.

- `config/` - a config directory: `mail.yaml` (eml mode over `../eml`) and three client YAML files.
- `eml/` - messages 01-06 (same as the Graph pages), 07 outside the 30-day window, 08 malformed (no Message-ID), a non-eml file.
- `graph/` - recorded-shape delta pages: page1 -> nextLink -> page2 (with an `@removed` item) -> deltaLink; an
  incremental page with one new message; a body lookup response. Items include `body`/`bodyPreview` on purpose, to
  prove the collector ignores fields it did not ask for.

Regenerate nothing by hand-editing ids: tests pin the expected events.
