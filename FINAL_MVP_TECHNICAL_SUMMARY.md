# Antler — Final MVP Technical Summary

**Status date:** 27 November 2026  
**Project:** Antler — AI-Powered Study Planner with Assessment and Deadline Tracking

## Current implementation

- Assessment records include a title, module, deadline, target and current word counts, priority, and status.
- The dashboard displays assessment progress derived from the saved word count and target.
- The Microsoft Word-style Document Workspace is the primary writing interface. Each assessment has one linked document; standalone documents are also supported. Rich-text HTML, extracted plain text, word count, save revision, and writing-estimator settings are persisted in SQLite.
- The workspace autosaves, supports manual save/retry, preserves supported formatting, and reports word-count progress, remaining words, and a time estimate based on remaining words.
- Calendar displays assessment deadlines from assessment records and stores custom events separately. Editing an assessment therefore changes its calendar deadline without creating a second stored event.
- The AI assistant uses a verified application-data path for factual assessment and calendar queries. It retrieves current records from the C# API and formats deterministic answers in JavaScript. Follow-ups resolve against refreshed records. Assessment topics or briefs not stored in Antler are reported as unavailable rather than inferred.
- General explanations and study advice use the optional local model path. Untrusted or malformed model output is withheld; application records are not presented as model-generated facts.

## Technology and architecture

- **Backend:** ASP.NET Core MVC / Razor on .NET 9, with Entity Framework Core 9 and Microsoft.Data.Sqlite.
- **Frontend:** Razor views and JavaScript ES modules, bundled by Vite 7.
- **AI runtime:** Transformers.js 4.3.2, using `onnx-community/LFM2.5-350M-ONNX`, q4 quantisation, and WebGPU in the browser. The UI estimates the model download at approximately 293.8 MB.
- **Data flow:** Browser views call same-origin C# endpoints. The server reads and writes SQLite; the AI assistant retrieves assessment and calendar context through `/Assessments/AiContext`. The local model is only used for conversational academic assistance, not as the source of verified record facts.
- **Database:** `App_Data/studyflow.db` by default. `Assessments` stores assessment metadata and current counts; `StudyDocuments` stores rich HTML, plain text, word count, revision, and estimator settings; `CalendarEvents` stores custom event details and optional assessment links; `AssessmentDrafts` retains legacy drafts. Each assessment can have at most one linked `StudyDocument`; deleting an assessment cascades to its linked document, while a calendar link is set null.
- **Schema setup:** Startup calls `EnsureCreated` and creates the document/calendar tables additively when absent. Existing legacy assessment drafts are copied into a linked document only when one does not already exist.

## Features still incomplete or limited

- The local model was not loaded during this stabilisation run. Its general academic response quality and generation time are therefore **not verified**. WebGPU was available in the test browser, but model loading was intentionally not initiated to avoid an unrequested large model-asset download.
- General model answers remain suggestions, not authoritative academic facts. For a useful assessment-specific explanation, the assessment brief/topic must first be recorded or supplied; the current assessment record does not contain a brief field.
- When several Calendar events match a broad query such as “my meeting,” the assistant asks the user to disambiguate. Using a distinctive event title returned the correct record and description.
- The dashboard still contains demo identity/sample study-plan content; the “My Modules” and “Study Planner” navigation items are not active. There is no university/LMS integration or multi-user authentication.
- Automated tests currently cover JavaScript behavior. The .NET/SQLite workflow was checked manually in a browser against a disposable database copy; there is no automated server integration-test project.
- Vite reports a bundle-size advisory for the Transformers.js chunk (>500 kB). The build succeeds; this advisory was not addressed because splitting or replacing the runtime is outside stabilisation scope.

## Verification performed

All application-data workflow testing below used a copy of the SQLite database. The original student database was not used for test writes.

| Check | Result |
|---|---|
| Create a 1,000-word assessment and open its linked document | Passed |
| Enter exactly 100 words | Passed: workspace showed 100 words |
| Dashboard progress | Passed: 100 / 1,000 words and 10% |
| Refresh document | Passed: content and count were retained |
| Rich-text formatting | Passed: bold formatting remained after reload |
| Save word count in SQLite and update assessment count | Passed: document and assessment both stored 100 |
| Remaining-word estimator | Passed: 900 words remaining; estimate updated from the remaining count |
| Edit deadline and check Calendar | Passed: changed deadline appeared on the calendar once; no linked duplicate event row |
| Save a timed Calendar meeting with a description | Passed: one event stored with the entered description and times |
| Ask about the uniquely named meeting | Passed: verified answer used the saved event description and time |
| Ask for the next deadline and follow up on remaining words | Passed: both answers reflected current saved assessment data |
| Basic greeting | Passed: deterministic greeting, without model inference |
| General academic question | Asked, but **not completed**: the UI correctly requested that the local model be loaded. Model inference was not run. |
| Restart application against the test database | Passed: assessment, 100-word document, deadline, and event remained available |
| SQLite integrity | Passed: `PRAGMA quick_check` returned `ok` for both original and test-copy databases |
| JavaScript tests | Passed: `npm test` — 77 passed, 0 failed |
| .NET and integrated frontend build | Passed: `dotnet build --no-restore` — 0 warnings, 0 errors. Vite emitted the bundle-size advisory above. |

## Running the application

Requirements: .NET 9 SDK, Node.js/npm, and a browser with WebGPU for local model inference.

```sh
npm ci
npm run build
dotnet build
dotnet run
```

The default database is `App_Data/studyflow.db`; keep a separate backup before database experiments. To use the assistant for general academic explanations, open **AI Study Assistant** and select **Load local AI model**. This may require downloading the model assets and a compatible WebGPU browser. Assessment and Calendar facts do not require model loading.

## Evidence useful for the final report

- Use the 100 / 1,000 words and 10% dashboard state as evidence of document-to-assessment progress integration.
- Use the saved/reloaded rich-text document and SQLite `StudyDocuments.WordCount` / `Assessments.CurrentWordCount` values as persistence evidence.
- Show the changed deadline in Calendar and the custom meeting description returned by the verified assistant path as evidence of Calendar integration.
- Cite the 77 passing JavaScript tests and successful .NET build, while explicitly documenting that live model generation was not evaluated in this run.
- The isolated test records were kept outside the project database and should not be presented as real student records.
