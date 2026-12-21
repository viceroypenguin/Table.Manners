# Northstar Supply demo

Use the .NET 11 SDK, the ASP.NET Core 10 runtime, and Node.js 24 or later with npm. Start the demo from the repository root.

```sh
dotnet run --project samples/Table.Manners.Demo
```

Open [Table.Manners on localhost](http://127.0.0.1:5208/tables/). The SQLite database contains a fictional supplier's products, customers, orders, and order items. The `order_summary` view joins customer and order data for a quick overview.

The launch profile listens on the loopback interface and enables SQL and row editing without a sign-in. Use it locally with trusted data. Running outside the `Development` environment disables these actions.

The sample seeds `northstar-supply.db` in its build output directory on first run and keeps edits across restarts. Set `Demo__DatabasePath` to use a different local SQLite file.
