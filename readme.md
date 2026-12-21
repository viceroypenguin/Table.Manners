# Table.Manners

Table.Manners is a .NET library in development for embedding a database workspace in an ASP.NET Core application.

## Building from source

Install the .NET 11 SDK and the .NET 10 runtime. Run these commands from the repository root.

```sh
dotnet build -c Release
dotnet pack src/Table.Manners -c Release --no-build -o artifacts
```

The library lives in `src/Table.Manners` and the xUnit test project lives in `tests/Table.Manners.Tests`.

## License

[MIT](license.txt)
