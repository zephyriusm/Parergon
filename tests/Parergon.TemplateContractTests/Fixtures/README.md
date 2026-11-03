# Test-only data

- `template_v8_minimal.json` is a valid v8 definition used by document, evaluation, and editing tests.
- `classic_camera_v6.json` is the single retained historical definition. `TemplateDirectoryUnificationTests.The_single_historical_document_is_a_rejected_input_not_an_executable_template` checks that the current serializer rejects this real v6 document. It is not loaded by a legacy engine or used as a live pixel baseline, and it is not published with the application.
- `logos.json`, `logo-registry.svg`, and `raster-logos/` supply controlled resource/codec fixtures. They do not populate the production template library.

The retired `legacy_templates/` tree is excluded from test copy items and removed from the repository. Current rendering tests use the production `templates/` definitions, controlled v8 documents, or direct Native physical contracts.
