# FinLab v0.2.4 — intelligent categorisation

> Source repository: first build the frontend using the [current README](../README.md). Historical test counts in this milestone guide refer to the version named in its heading.

## Upgrade and use

1. Stop the local FinLab API. Back up `Data` (or your chosen `FINLAB_DATA_DIRECTORY`) before replacing the source files with this release. The new SQLite table and category IDs are added in place; old categories and transfers are unchanged.
2. In the FinLab PowerShell terminal run `dotnet test FinLab.sln --no-restore` (restore first if needed). Then `dotnet run --project src/FinLab.Api --no-restore`. Hard-refresh the browser (Ctrl+F5) and confirm v0.2.4.
3. Open **Categories** directly, use **Review categories** on Overview, or **Categorise movements** immediately after a reviewed account import. Pick a month containing imported movements. No need to re-import previously saved statements. The default filter is Uncategorised only.
4. Recognised merchants are proposed and selected, but no assignment is saved yet. Review each proposed category, correct it with the dropdown, or deselect it. Unknown descriptions have an empty dropdown; choose any compatible category manually. Use **Approve selected** to save the selected set transactionally (maximum 50 per page). For movements not yet categorised, the overview continues to display Uncategorised until approval.
5. Optionally select **Remember [merchant] for future imports** on a specific row before approval. This is explicit authorisation to automatically assign the category on future imports with the same recognized merchant or exact normalized description. For already assigned movements, turn off Uncategorised only, change the category if needed, and use **Remember merchant**. Rules are direction-bound, and are applied to new rows only; existing unassigned matching rows receive a suggestion. The import confirmation reports the number categorised from remembered rules.
6. **Show rules** lists saved merchant rules; Forget removes the future rule, not historical assignments. To undo a previously saved category, disable the filter and select Uncategorised, which does not automatically remove a remembered rule. Confirm transfers in the Transfers view so both sides are excluded from spending/income even if one had a category before linking.
7. Optional local AI: configure a downloaded local model and disable Ollama cloud features as described in [integrated acceptance, section E](INTEGRATED_ACCEPTANCE.md#e-optional-local-llama-category-suggestion). Then use **Suggest** per row or **Suggest with local AI** for up to five unknown rows on the page. Requests are sequential to reduce memory demand. Suggestions remain drafts. No API call is made unless you explicitly confirm use; model unavailability does not break deterministic suggestions or manual review. Descriptions are shortened and identifier-reduced, not guaranteed anonymized.

Example starter suggestions: grocery chains → Groceries; fuel stations → Fuel; electricity suppliers → Electricity; telecom operators → Telecommunications; sports retailers → Sports & fitness; streaming services → Subscriptions. Existing category IDs are retained and these finer categories are added. Merchant matches are heuristics, not transaction facts: a fuel-station shop or a supermarket purchase could need a different category. Unknown merchants use an exact normalized string, not fuzzy similarity; some descriptions cannot safely be remembered. Transfer-shaped memo text and ambiguous cash movements remain manual; only confirmed pairs are excluded from external cash-flow totals. Rules are stored in the local, unencrypted ledger database as a versioned digest, label, direction and category. They never alter imported dates, amounts, descriptions or balances.

## Acceptance checks

Use existing fictional demos or inspect real statements exclusively on the local PC. Do not send private text, PDF files, screenshots or databases for debugging.

- Open an existing month and verify suggested categories are displayed on unassigned movements without changing the saved category totals before approval.
- Deselect a suggestion and approve several others; check that the Overview shows the resulting category totals and the deselected row remains unassigned. Debit/credit totals must be identical before and after categorisation.
- Choose a category for an unfamiliar merchant, opt in to Remember, approve, and inspect the remembered rule. Reimport a different statement with a matching merchant; verify it is categorised automatically. Exact duplicate import must not add rows. Remove the remembered rule and verify past categories remain.
- Confirm a transfer pair, then verify those two movements remain outside both categories and income/spending totals. Confirmed transfers must not be selectable for bulk categorisation.
- For optional AI, check the selected suggestions before approving. Test one unavailable model request: the local rule/manual workflow remains usable.
- `dotnet test FinLab.sln --no-restore`: 122 tests expected in this release. Source includes new C# tests but no local .NET SDK was available in the authoring environment. Frontend component tests and SQL tests passed there; on Windows, the live end-to-end workflow still needs validation.

## v0.2.6 — expanded category catalogue

Open **Categories → Manage categories**. Create a custom category with a name, money-out/in direction and compatible group. It becomes available immediately in both grouped movement selectors and future local model suggestions; optionally remember a merchant using it. See [category catalogue acceptance](CATEGORY_CATALOG_LOCAL_TEST.md).
