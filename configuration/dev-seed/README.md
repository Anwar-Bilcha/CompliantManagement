# Development seed data

Files in this folder are loaded **only** when `Seed:Enabled` is true (Development). They create demo
user accounts for tenants imported from `configuration/tenants`. The password is taken from
`Seed:DefaultPassword` in `appsettings.Development.json`. Never enable seeding in production.
