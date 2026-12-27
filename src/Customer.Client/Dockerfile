FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /build

COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/Customer.Client/Customer.Client.csproj src/Customer.Client/
RUN dotnet restore src/Customer.Client/Customer.Client.csproj

COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/Customer.Client/ src/Customer.Client/
RUN dotnet publish src/Customer.Client/Customer.Client.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Customer.Client.dll"]