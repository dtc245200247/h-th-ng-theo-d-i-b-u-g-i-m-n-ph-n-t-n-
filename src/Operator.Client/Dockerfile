FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /build

COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/Operator.Client/Operator.Client.csproj src/Operator.Client/
RUN dotnet restore src/Operator.Client/Operator.Client.csproj

COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/Operator.Client/ src/Operator.Client/
RUN dotnet publish src/Operator.Client/Operator.Client.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Operator.Client.dll"]