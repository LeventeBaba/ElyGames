# ElyGames.Backend.Tests

This MSTest project checks the backend’s source conventions, service behavior, and HTTP and SQL Server integration. Run the commands below from the solution root with the .NET 10 SDK.

## Find a test

| Folder | When to look there |
| --- | --- |
| [ArchitectureTests](ArchitectureTests/) | Source conventions such as one type per file, type and file naming, member spacing, and which declarations are allowed in backend folders. [SolutionSourceLoader](Infrastructure/SolutionSourceLoader.cs) locates the C# source and parses it with Roslyn. |
| [UnitTests](UnitTests/) | Focused checks for validation, authentication decisions, device proof, password hashing, email rendering and delivery, and the password-reset queue. |
| [IntegrationTests](IntegrationTests/) | End-to-end API and database checks for startup and schema initialization, authentication, devices, password reset, cleanup, email templates, retries, and logging. |
| [Infrastructure](Infrastructure/) | The API test host, SQL Server fixture, test authentication helpers, and architecture-test utilities. |
| [Fakes](Fakes/) | Test services, repositories, recording email transport, and clocks used to reproduce specific scenarios. |

## Run the tests

```sh
dotnet test ElyGames.slnx
dotnet test ElyGames.slnx --filter "TestCategory=Architecture"
dotnet test ElyGames.slnx --filter "TestCategory=Unit"
dotnet test ElyGames.slnx --filter "TestCategory=Integration"
```

Architecture and unit tests need only the SDK and restored packages. Integration tests also require Docker running Linux containers and access to pull the SQL Server image named in [SqlServerTestFixture.cs](Infrastructure/SqlServerTestFixture.cs). The fixture shares one disposable SQL Server container across the run, creates an isolated database for each test, and cleans up after the run. [ElyGamesApiFactory](Infrastructure/ElyGamesApiFactory.cs) starts the API with test database and signing settings and replaces SMTP with a recording transport. The integration suite uses its own settings, including when run from a fresh checkout.

Add a unit test for an isolated rule or edge case. Add an integration test when correctness depends on HTTP binding or authorization, SQL behavior, transactions, or multiple components working together.
