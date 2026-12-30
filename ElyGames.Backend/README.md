# ElyGames.Backend

The .NET 10 ASP.NET Core API for ElyGames. See the [solution README](../README.md) for local setup.

## Find your way around

| Area | Where to look |
| --- | --- |
| Application startup | [Program.cs](Program.cs) wires dependency injection, configuration, middleware, authentication, Swagger, and database initialization. [Properties/launchSettings.json](Properties/launchSettings.json) defines the local HTTPS launch profile. |
| HTTP endpoints | [Controllers](Controllers/) contains `AuthController`, `DeviceController`, `EmailTemplateController`, and `LogController`. Routes start with `/ElyGames/`. |
| API contracts and validation | [Requests](Requests/) and [Responses](Responses/) contain the DTOs. [RequestValidationService](Services/Core/RequestValidationService.cs) validates request shapes and fields using [DataValidationService](Services/Core/DataValidationService.cs) and [Constants](Constants/). |
| Application logic | [Services/Core](Services/Core/) contains the implementations. [Abstractions](Abstractions/) contains interfaces for services, repositories, and persistence. [Internals](Internals/) holds feature-specific options, enums, and helper types. |
| SQL and transactions | [Repositories](Repositories/) contains SQL queries and Dapper mappings. [UnitOfWork](Persistence/UnitOfWork.cs) manages the scoped SQL connection and transaction. [Models](Models/) holds persisted entities. |
| Schema and startup data | [BackendInitService](Services/Core/BackendInitService.cs) coordinates initialization. [DbSchemaInstaller](Persistence/DbSchemaInstaller.cs) runs the embedded [table creation scripts](Persistence/DbTableCreationScripts/). [DbMigrator](Persistence/DbMigrator.cs) runs versioned upgrades when migration scripts are supplied. |
| Background work | [Services/HostedServices](Services/HostedServices/) handles email retries, queued password-reset requests, cleanup of users, codes and sessions, and log maintenance. |
| Exceptions and logs | [Exceptions](Exceptions/) defines application exceptions. [ServerErrorLoggingMiddleware](Middleware/ServerErrorLoggingMiddleware.cs) records server errors. [Internals/Logging](Internals/Logging/) configures daily structured log files. |

Trace a feature from its controller to its core service and then to its repository and unit of work. Start with the controller and DTOs when changing the API contract, or the repository and SQL scripts when changing how data is stored.

## Feature entry points

- **Authentication and devices.** Start in [AuthController](Controllers/AuthController.cs) or [DeviceController](Controllers/DeviceController.cs), then follow [AuthService](Services/Core/AuthService.cs), [DeviceSessionService](Services/Core/DeviceSessionService.cs), and [DeviceSessionRepository](Repositories/DeviceSessionRepository.cs). Device proof handling lives in the [HTTP handler service](Services/Core/DeviceProofHttpHandlerService.cs) and [proof service](Services/Core/DeviceProofService.cs).
- **Email templates and delivery.** Start with [EmailTemplateService](Services/Core/EmailTemplateService.cs) for template management and [EmailTemplateValidationService](Services/Core/EmailTemplateValidationService.cs) for HTML and placeholder checks. The embedded [English and Hungarian defaults](DefaultResources/EmailTemplates/) have a shared [template index](DefaultResources/EmailTemplates/index.json). Follow [EmailBuilderService](Services/Core/EmailBuilderService.cs), [EmailDeliveryService](Services/Core/EmailDeliveryService.cs), and [EmailService](Services/Core/EmailService.cs) for rendering, retry coordination, and SMTP.
- **Log administration.** Start in [LogController](Controllers/LogController.cs) and [LoggingService](Services/Core/LoggingService.cs). Retention settings are stored by [LogRetentionSettingsRepository](Repositories/LogRetentionSettingsRepository.cs) and applied by [LogMaintenanceHostedService](Services/HostedServices/LogMaintenanceHostedService.cs).
