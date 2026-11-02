FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props global.json ./
COPY src/BuildingBlocks/EnviroWatch.Common/EnviroWatch.Common.csproj src/BuildingBlocks/EnviroWatch.Common/
COPY src/BuildingBlocks/EnviroWatch.Contracts/EnviroWatch.Contracts.csproj src/BuildingBlocks/EnviroWatch.Contracts/
COPY src/Services/Ingestion/EnviroWatch.Ingestion.Worker/EnviroWatch.Ingestion.Worker.csproj src/Services/Ingestion/EnviroWatch.Ingestion.Worker/
RUN dotnet restore src/Services/Ingestion/EnviroWatch.Ingestion.Worker/EnviroWatch.Ingestion.Worker.csproj

COPY src/BuildingBlocks/ src/BuildingBlocks/
COPY src/Services/Ingestion/EnviroWatch.Ingestion.Worker/ src/Services/Ingestion/EnviroWatch.Ingestion.Worker/
RUN dotnet publish src/Services/Ingestion/EnviroWatch.Ingestion.Worker/EnviroWatch.Ingestion.Worker.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV DOTNET_ENVIRONMENT=Production
ENTRYPOINT ["dotnet", "EnviroWatch.Ingestion.Worker.dll"]
