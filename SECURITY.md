# Security policy

## Deployment boundary

WarePro is a desktop client with direct SQL Server connectivity, intended for a trusted LAN or local workstation. Do not expose the SQL Server directly to the internet. Use a restricted SQL principal for application access, a separate privileged identity for schema maintenance, TLS with a trusted server certificate for remote connections, and database backups. The default local-development trust options must not be copied into production. Application role checks are not a security boundary against users with direct database credentials or modified clients.

## Authentication and demo data

A fresh installation must obtain its administrator password from the supported setup workflow. Never provision a real database with historical demo schemas. The sanitized workbook is an opt-in demonstration fixture only. Change any temporary password on first sign-in. Do not commit live exports, private keys, credentials or personal data.

## Reporting

Please use GitHub private vulnerability reporting on the public project once enabled. Avoid posting credentials, customer data or working exploitation details in public issues. Include the affected version, reproduction steps using synthetic data and expected impact. No support response SLA is promised.

## Supported builds

Use a currently patched .NET runtime and supported SQL Server. Official update packages must pass the built-in hash and publisher-signature verification. Source builds are not signed official releases.
