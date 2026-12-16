# Job Application Tracker

A Software Engineering course project for tracking job applications.

- `JobTracker`: ASP.NET Core (.NET 10) backend API with PostgreSQL, EF Core, and Identity.
- `JobTracker.Web`: separate React + TypeScript frontend using Vite.

Features include accounts, application tracking, search, and dashboard statistics.

Demo video: https://youtu.be/ctc8L3VCavw

## Setup

Requires .NET 10, PostgreSQL, Node.js 22.x, and npm 10+.

Run commands from the repository root. Start PostgreSQL and create a database named `jobtracker`. Set your local connection string, replacing the username and password as needed:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=jobtracker;Username=postgres;Password=YOUR_LOCAL_PASSWORD" --project JobTracker/JobTracker.csproj
```

Keep database credentials out of the repository.

## Run

Start the API:

```bash
dotnet run --project JobTracker/JobTracker.csproj --launch-profile http
```

The API applies pending EF Core migrations before accepting requests in every environment.
Restarting an up-to-date database preserves its data and does not reapply migrations.
The database user must have permission to update the schema. If the database is
unavailable or a migration fails, the API logs the failure and exits without starting.
Creating new migrations still requires `dotnet ef migrations add`; running
`dotnet ef database update` manually is no longer needed for startup.

Start the frontend in another terminal:

```bash
npm --prefix JobTracker.Web install
npm --prefix JobTracker.Web run dev
```

Open the frontend URL printed by Vite. Requests to `/api` are forwarded to `http://localhost:5099`, so local development does not need browser CORS configuration.

## API Foundation (KAN-69)

- Health: `GET http://localhost:5099/api/health` returns **200** and `{"status":"healthy"}`. It checks the API host, not the database.
- Readiness: `GET http://localhost:5099/api/health/ready` returns **200** when PostgreSQL is reachable and **503** when it is unavailable.
- Swagger: `http://localhost:5099/swagger` in Development; OpenAPI JSON is at `/openapi/v1.json`.
- Errors: API errors use JSON Problem Details with a request path and trace ID.

The server no longer hosts Blazor pages. The old Blazor UI and the `JobTracker.Client` project were removed in KAN-74.

Database models and migrations are preserved. Cookie authentication APIs are implemented in KAN-70; see [authentication endpoints, CSRF setup, and API checks](docs/authentication.md). The React frontend provides registration, login, and cookie-backed session handling. Authenticated users can list, search/filter, create, and edit applications, including updating their status, through the KAN-71 API. Application write requests include the API's required CSRF token.

The React application list also supports importing CSV files through `POST /api/applications/import`. The CSV must have these columns, in order: `CompanyName,JobTitle,Location,Salary,JobUrl,ApplicationDate,Status,Notes`. Use `YYYY-MM-DD` dates, invariant decimal notation, and a valid status name; optional values may be left blank. Imports are limited to 1 MB and 500 rows and are all-or-nothing.

Only one CSV import per user may run at a time, including across API instances using the same PostgreSQL database. An overlapping request receives HTTP 409 Problem Details; retry after the first import finishes. Different users may import concurrently. The guard does not prevent duplicate imports submitted after a prior import completes. A transaction and database connection remain open while the request is read and processed, so configure appropriate upload and database idle-in-transaction timeouts. The advisory-lock key is a stable 64-bit hash of the user ID; a hash collision could exceptionally reject an unrelated user's import.

Inside one API instance, a singleton `ActiveImports` (a `ConcurrentDictionary` of user IDs) rejects an overlapping import before any database transaction is opened. The PostgreSQL lock still covers imports that land on different instances.

## Dashboard statistics

The Overview also shows the next three scheduled interviews and up to three
priority applications. **View schedule** opens Interviews, and **View all
priority** applies the priority filter in Applications.

The overview summarizes all of the signed-in user's applications regardless of list filters or pagination. It counts applications by current status and by application date (one row per month with applications, newest first).

Interview and offer totals count each application that reached the corresponding status once, even if its status changed later. The application-to-interview rate divides the interview total by all tracked applications. The interview-to-offer rate divides the number of applications with both milestones by the number that reached Interview. A rate with no denominator is shown as N/A.

On upgrade, existing applications get milestone credit for their current Interview or Offer status. Earlier transitions were not stored and cannot be recovered.

## Favorites and priority

The Favorite and Priority buttons in the application list toggle independent flags. Use the priority filter to show only priority or only non-priority applications. The API applies the filter before paginating the results.

## Documents

Open **Documents** to upload, download, or delete your CVs and other files. The
library accepts PDF and DOCX uploads up to 5 MB per file and checks that the
stored bytes match the selected format. Use **Documents** on
an application row to upload directly to that application or attach an existing
upload. A document can be attached to one application at a time. Detaching a
document or deleting its application keeps the file in your library. Deleting
a document removes the file. Uploads are stored in PostgreSQL and available only
to the signed-in account that owns them.

## Interviews

Open **Interviews** on an application row to add an interview. An application
can have multiple interviews. Each interview records a date and time, type,
and optional location, meeting link, interviewer, and notes. Use the sidebar
**Interviews** link for the upcoming schedule across all applications, or
switch to **All interviews** for past entries. Edit and delete interviews from
either view. Times are stored in UTC and displayed in your browser's time zone.
Scheduling an interview leaves the application status unchanged. Deleting an
application also deletes its interviews.

## Application timeline

Open **Timeline** on an application row to add dated notes and review status
changes. New notes and status changes appear newest first. Existing application
notes remain visible above the timeline and can still be edited in the
application form. Status changes are recorded from the time this feature is
installed. New and CSV-imported applications start their timeline with an
"Added as ..." entry for their first status. Deleting an application also
removes its timeline.

## Generic page mapping

`PagedResponse<T>` defines the generic method `Map<TResult>(Func<T, TResult> map)`.
It converts a page's items to another type while preserving the page number, page
size, and total count. The API calls the shared `From<TSource>` factory to build
a response directly from the requested database rows. The filter and pagination
tests use `Map` to read a page of company names while retaining its paging metadata.

For example, the same page can produce labels or flags without repeating the
item projection and paging metadata construction:

```csharp
var page = new PagedResponse<int>([3, 1, 2], Page: 2, PageSize: 3, TotalCount: 8);
PagedResponse<string> labels = page.Map(value => $"Application {value}");
PagedResponse<bool> flags = page.Map(value => value > 1);
```

This keeps the conversion and metadata copying in one implementation for every
source and result type. `PagedResponseTests` verifies reuse with both result types
and checks that mapping preserves paging information and the original items.

## Project structure

Application routes are implemented in `JobTracker/Controllers/ApplicationsController.cs`.
The controller receives application and CSV import service interfaces through its
constructor; authentication endpoints use `IAuthService`. The application service
uses `IJobApplicationRepository`, implemented with EF Core in the data layer.
Implementations are registered in `Program.cs`.

`JobTracker.UnitTests` tests models, API contracts, query extensions, and service
behavior without a web host or database. Service tests use NSubstitute in place
of the application repository. `JobTracker.IntegrationTests` exercises the API
through HTTP and contains the PostgreSQL import test. Its `TestSupport` folder
contains the test host and HTTP helpers.

Both test projects mirror the backend folder structure for the code they test.
For example, tests for `JobTracker/Services` live under `Services` in the
appropriate test project. Test-only fixtures and helpers live under `TestSupport`.

## Live monitoring

Set an OTLP endpoint to export metrics from the API, or leave it unset to run
without an external collector. Start the standalone Aspire dashboard locally
with Docker or the equivalent `podman` command:

```bash
docker run --rm -d --name jobtracker-monitoring \
  -p 127.0.0.1:18888:18888 -p 127.0.0.1:4317:18889 \
  mcr.microsoft.com/aspire/dashboard:latest
docker logs jobtracker-monitoring
```

Open the login URL from the dashboard logs. Start the API with your local
PostgreSQL connection configured:

```bash
OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317 \
OTEL_EXPORTER_OTLP_PROTOCOL=grpc \
OTEL_METRIC_EXPORT_INTERVAL=5000 \
dotnet run --project JobTracker/JobTracker.csproj --launch-profile http
```

In **Metrics**, select the **JobTracker** service. Load the app or import a CSV,
then look for these instruments:

- `http.server.request.duration` records response times and request counts by
  route and status code. The count of responses with a 4xx or 5xx status shows
  client and server errors.
- `http.server.active_requests` shows requests currently in progress.
- `jobtracker.database.ready` reports `1` when PostgreSQL can be reached and `0`
  otherwise. With export enabled, the API runs this check every 10 seconds.
- `dotnet.process.cpu.time` and `dotnet.process.memory.working_set` show runtime
  resource usage.
- `jobtracker.applications.created` and `jobtracker.applications.imported` count
  new applications made by hand or by CSV import.
- `jobtracker.applications.status_changes` counts status changes, split by the
  new status, so you can see how many applications move to Interview or Offer.
- `jobtracker.interviews.scheduled` (split by type) and
  `jobtracker.documents.uploaded` count interviews and uploads.
- `jobtracker.imports.active` shows CSV imports running right now.

To demonstrate an outage, pause a disposable PostgreSQL container after the
API has started. `/api/health` stays **200** while `/api/health/ready` returns
**503**, and the database readiness metric drops to `0`. Resume the container
to show recovery. Stop the local dashboard with
`docker stop jobtracker-monitoring` when finished.

## Checks

```bash
dotnet build
dotnet test
npm --prefix JobTracker.Web run lint
npm --prefix JobTracker.Web run build
```

Run either suite on its own from the repository root:

```bash
dotnet test JobTracker.UnitTests/JobTracker.UnitTests.csproj
dotnet test JobTracker.IntegrationTests/JobTracker.IntegrationTests.csproj
```

Both suites use `coverage.runsettings`. CI collects a report from each suite and
requires at least 80% combined backend line coverage. A line covered by either
suite counts once.

PostgreSQL-specific import concurrency tests require a **disposable, empty database**. Set `JOBTRACKER_TEST_POSTGRES` to its connection string before running `dotnet test`; the tests create tables and test users in that database. Without this setting those tests are skipped, unless `JOBTRACKER_REQUIRE_POSTGRES_TESTS` is `true`, in which case they fail instead. CI starts a disposable PostgreSQL service and requires these tests.
