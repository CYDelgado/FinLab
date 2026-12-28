# FinLab v0.2.6 — expanded category catalogue

> Source repository: first build the frontend using the [current README](../README.md). Historical test counts in this milestone guide refer to the version named in its heading.

Before upgrading, stop FinLab and back up the local Data folder. Extract the updated source, restart the API and hard-refresh the browser. The additive schema adds category metadata and default categories without changing prior assignments or financial source rows.

## What is new

59 starter categories (49 outflow, 10 inflow), in groups for food, home, transport, travel, health, family, shopping, leisure, financial costs, other outflow and income. In particular:

- Travel & accommodation: Hotels & accommodation, Flights, Travel activities & attractions, Other travel expenses.
- Transport & vehicles: Transport (the existing general category), Public transport & passes, Rail & intercity coach, Fuel, Tolls & parking, Taxi & rideshare, Vehicle maintenance, Car rental.
- More detailed household, health, education, family, entertainment, clothing and income categories.

Known transport/travel merchant suggestions are more specific (e.g. urban transport operators, accommodation platforms and airlines). They remain proposals, not verified spending facts. Remembered rules take precedence; if you previously remembered a merchant under generic Transport, existing and future already-learned classifications will not silently change. Update that merchant's category and use Remember merchant again, or forget the old rule. Cash withdrawal classifications indicate unallocated cash outflow, not verified final spending.

## Create your own

In **Categories → Manage categories**, enter a category name (1–60 characters), select Money out or Money in, and choose a group. Click **Add category**. The new category is immediately visible in the correct direction's grouped classification dropdown. You can rename your custom categories while keeping their IDs and historical assignments. Only unused custom categories can be removed; remove/reassign references and forget any learned rules before deletion. Built-in categories are not editable/deletable. Maximum 50 custom categories to bound local model prompts and keep selectors usable.

## Acceptance

1. Existing imported ledger movements, categories, invoice links and transfers remain unchanged.
2. Locate Hotels & accommodation in Travel & accommodation; locate Public transport & passes in Transport & vehicles. Verify both are available on an outgoing debit row, never on a credit.
3. Create a fictional category in Travel & accommodation, assign a movement to it, rename, and verify Overview reflects the new label without changing outflow total. Remove should fail while a movement or remembered rule references it. Clear/reassign the movement and forget any rule; remove should then succeed.
4. Check a public transportation/accommodation merchant suggestion and correct/approve as appropriate. Remember a custom category and import a different statement with a matching merchant; verify future import categorises it automatically. Model suggestions remain optional and explicit.
5. Run `dotnet test FinLab.sln --no-restore` (137 expected tests) and check the new `npm run test:category-catalog` in `src/finlab-web` if Node is installed. Existing frontend and SQL tests passed in the authoring environment; C# tests, live UI and Ollama need local validation.
