# Agent guidance: visitMyHarbour

## Documentation

Keep detailed architecture documentation and diagrams in the existing [ProteanCMS Azure DevOps wiki Git repository](https://eonicsource.visualstudio.com/ProteanCMS/_git/ProteanCMS.wiki.git). A local clone is available at `D:\HostingSpaces\ProteanCMS.wiki`; consult relevant pages there before making architectural changes. This path is specific to this development environment; if unavailable, ask for the local wiki location. Remote access requires appropriate Azure DevOps permissions. Keep essential coding guidance in this file alongside the code.

## Repository boundaries and architecture

- This repository contains the visitMyHarbour site, not the entire ProteanCMS framework.
- `wwwroot` is the IIS website root; local development uses `https://local.visitmyharbour.com`.
- `VMH_Sol\VMH_Sol.slnx` references the site, shared ProteanCMS projects, addon projects, and `assemblies\Protean.VisitMyHarbour.Charts`.
- `/ptn` maps to the separate shared ProteanCMS `V6_wwwroot\ptn` directory. Changes there can affect other sites. Prefer site overrides for site-specific requirements; trace shared callers before changing framework behaviour.
- `wwwroot\protean.web.config` selects `/themes/vmh/layout-base.xsl` for pages and `/themes/vmh/ajax.xsl` for AJAX. Treat configuration as sensitive; never print or copy credentials.
- `wwwroot\themes\vmh` contains theme XSL, JavaScript, and SCSS. Use existing Bootstrap 5 and Font Awesome conventions.
- `wwwroot\xsl\InstalledModules.xsl` wires module stylesheets into the site. `wwwroot\modules` contains content XForms and module rendering; `wwwroot\features` contains feature rendering and integration.
- XForms declare instances, binds, and controls in XML. C# processes forms; XSLT renders HTML and initialization scripts. Read all three layers before changing behaviour.
- XSL templates are selected by both `match` and `mode`; import precedence matters. Local variables are not shared between templates: use parameters or declare them in each required scope.
- Reuse existing controls and helpers before introducing libraries or abstractions. Preserve existing encoding, line endings, and unrelated working-tree changes. Use Windows paths for filesystem operations.

## Member content editing

Request flow:

1. `wwwroot\features\membership\membership.xsl` renders the edit link and modal container.
2. `wwwroot\themes\vmh\js\UserEditable.js` requests `/ptn/tools/ajaxContentForm.ashx` and submits forms using the jQuery Form plugin.
3. The shared `DeliverAjaxElmt` handler initializes `Cms`; `GetAjaxHTML` calls `GetAjaxXML` to build response XML.
4. `wwwroot\themes\vmh\ajax.xsl` renders the modal and control scripts.

Invariants:

- Load a response containing `.modal-dialog` into the modal root, not every descendant dialog. Nested loading targets can duplicate forms, IDs, and editor initialization.
- Keep loaded dialog sizing consistent with the loading placeholder. Check initial loading and save/validation responses when changing modal behaviour.
- Do not add preview-menu generation to AJAX fragments. Preview/session state is not presentation-only: `PreviewUser = 0` can override the authenticated user on later requests.
- Edit permission and ownership are separate checks. Never infer ownership from a supplied content ID or browser restriction. Verify server-side authorization before enabling new editing paths.

## TinyMCE and configurable validation

- Use `/ptn/libs/tinymce/tinymce.min.js` and `/ptn/libs/tinymce/jquery.tinymce.min.js`, not paths copied from another site's theme.
- The adapter can expose a temporary `tinymce` placeholder while loading. Check that API methods are functions before calling them; existence of the global alone is insufficient.
- TinyMCE uses an iframe: configure fonts and content styles for that iframe, not just the parent page.
- `data-max-words` on an XForm textarea configures AJAX word-limit feedback and submission validation. The basic Organisation profile sets it to `35`; unrestricted fields omit it.
- Browser-side validation is UX, not a security boundary. Requirements that must survive direct requests also need server-side validation.

## XSL caching and generated JavaScript

- Compiled XSL transforms are cached. Editing source does not prove the browser received the new transform.
- For local AJAX debugging, add `recompile=1` to the handler request and inspect the actual response. Do not permanently force recompilation in production.
- XML output can serialize `&` as `&amp;` inside scripts. HTML consumption can then produce invalid JavaScript. Prefer nested conditions rather than emitting `&&` in XML-serialized scripts.
- Validate serialized HTML/JavaScript, not merely XML well-formedness or source templates.

## Validation and operational safety

- Open `VMH_Sol\VMH_Sol.slnx` in Visual Studio and build the affected project or website. Shared references require the separate ProteanCMS/addon checkouts at the paths declared in the solution.
- While debugging, confirm changes reached the running process. Stop/rebuild/restart when required; edited source does not automatically update a loaded DLL.
- For XSL changes, check XML syntax and exercise the relevant transform. For script changes, inspect the response and browser Console/Network panels.
- For modal changes, verify initial load, reopening, editor initialization, failed validation, successful save, and continued login on a subsequent page request.
- For word limits, test below, exactly at, and above the limit, including formatted text, pasted content, and undo/redo.
- Reuse existing tests where available. Report missing coverage and validation blockers rather than claiming unverified success.
- Distinguish dependency-resolution/XML-download tooling issues from errors introduced by changes. Do not alter dependencies to hide unrelated failures.
- Do not restart IIS, recycle application pools, deploy, or change database records without explicit approval. Prefer scoped read-only diagnosis. Never expose credentials, account data, or session cookies.
