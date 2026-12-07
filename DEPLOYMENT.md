# Deployment Guide

## Local development

Requirements:

- .NET 8 SDK
- Visual Studio or the .NET CLI

Run from the project folder:

```powershell
dotnet run
```

The normal local profile uses the configured HTTPS/HTTP launch settings. The `demo` profile runs a separate demonstration database using `ScholarSync.Demo.db`.

## Temporary demonstration URL

For a short demonstration from a local computer, a tunnel service such as Cloudflare Tunnel can expose the running application. Start the application first, then point the tunnel to the actual local port. This is suitable for testing only and should not be treated as permanent hosting.

## Production settings

Do not commit passwords, SMTP credentials, database files, or publish profiles. Configure these values through the hosting provider’s environment settings:

- `ConnectionStrings__DefaultConnection`
- `DatabaseProvider` (`SqlServer` for production SQL Server; omit it or use `Sqlite` for local development)
- `Smtp__Host`
- `Smtp__Port`
- `Smtp__Username`
- `Smtp__Password`
- `Smtp__FromAddress`
- `Smtp__EnableSsl`

For Gmail SMTP, use `smtp.gmail.com` on port `587` with SSL enabled. Use the Gmail address as the username and sender address, and store a dedicated Google App Password as the SMTP password. Do not place the App Password in `appsettings.json` or commit it to GitHub.

For SMS and WhatsApp, configure `Twilio__AccountSid`, `Twilio__AuthToken`, `Twilio__SmsFrom`, `Twilio__WhatsAppFrom`, and the public HTTPS `Twilio__StatusCallbackUrl` through the hosting provider. Do not commit Twilio credentials. Use international phone numbers for guardians and complete Twilio sender/WhatsApp approval before testing delivery.

SQLite requires persistent storage. The database file and uploaded crest files must be stored on persistent disk. For multiple schools or higher traffic, move from SQLite to a managed database and use managed object storage for uploads.

ScholarSync keeps SQLite as the local default. For Azure SQL production, set `DatabaseProvider` to `SqlServer` and set `ConnectionStrings__DefaultConnection` to the Azure SQL connection string. On first startup, the application creates the SQL Server schema from the current EF model and seeds the initial school settings and subjects. Take a database backup before the first production deployment and test the deployed application before importing live records.

## Azure App Service

The repository contains an Azure deployment workflow. Configure the required GitHub environment values before using it:

- `AZURE_WEBAPP_NAME`
- `AZURE_WEBAPP_PUBLISH_PROFILE`

Configure production application settings in Azure, confirm persistent storage, and test the deployed URL before sharing it with a school.

## Release checklist

- Build succeeds with no warnings or errors.
- Production connection settings are configured securely.
- Admin account exists and uses a strong password.
- School branding and academic year are configured.
- Classes and teacher assignments are reviewed.
- Database backup and restore procedures are understood.
- Login, password reset, student registration, attendance, grades, fees, printing, and reports are tested.
