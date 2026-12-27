FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /build

COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/Tracking.Api/Tracking.Api.csproj src/Tracking.Api/
RUN dotnet restore src/Tracking.Api/Tracking.Api.csproj

COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/Tracking.Api/ src/Tracking.Api/
RUN dotnet publish src/Tracking.Api/Tracking.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Tracking.Api.dll"]