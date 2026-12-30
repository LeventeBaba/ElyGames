# ElyGames

*Games born from elation, remembered by time.*

ElyGames is an online party-game platform in development. The solution currently contains the ASP.NET Core backend and its automated tests. The backend covers account registration and email verification, password reset, device sessions, and administration of email templates and logs.

## Explore the solution

| Start here | What you will find |
| --- | --- |
| [ElyGames.Backend](ElyGames.Backend/README.md) | API entry points, services, persistence, background workers, and embedded email templates. |
| [ElyGames.Backend.Tests](ElyGames.Backend.Tests/README.md) | MSTest architecture, unit, and integration tests, with commands for running each group. |
| [ElyGames.slnx](ElyGames.slnx) and [Directory.Packages.props](Directory.Packages.props) | The Visual Studio solution and shared NuGet package versions. |

## Run the backend locally

1. Install the .NET 10 SDK and have a SQL Server or Azure SQL database available. For a fresh setup, create an empty database named `ElyGames`.
2. On a fresh checkout, copy [example.appsettings.json](ElyGames.Backend/example.appsettings.json) to `ElyGames.Backend/appsettings.json`. Set `ConnectionStrings:ElyGames` to a connection string that specifies both the server and database, and set `Jwt:Key` to a Base64-encoded random key of at least 32 bytes before encoding.
3. For email workflows, fill in the SMTP credentials under `Email` and set `Frontend:BaseUrl` and `Frontend:Routes` for the links in messages. Keep local settings and environment-specific overrides in the ignored backend settings files.
4. Run the Debug configuration with the `https` profile in Visual Studio, or run the command below from the solution root. Startup creates the schema and seeds the default templates in an empty database. In Debug with the Development environment, Swagger UI is available at [https://localhost:7027/swagger](https://localhost:7027/swagger).

```sh
dotnet run --project ElyGames.Backend --launch-profile https
```

## Copyright

Copyright © 2026 Levente Baba. All rights reserved.

The ElyGames source code is published for portfolio review. Use, modification, or redistribution of the ElyGames source code requires prior written permission, except as permitted by applicable law or GitHub’s Terms of Service. Third-party components remain subject to their own licenses. See [NOTICE.txt](NOTICE.txt).
