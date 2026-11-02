FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props global.json ./
COPY src/BuildingBlocks/EnviroWatch.Common/EnviroWatch.Common.csproj src/BuildingBlocks/EnviroWatch.Common/
COPY src/BuildingBlocks/EnviroWatch.Contracts/EnviroWatch.Contracts.csproj src/BuildingBlocks/EnviroWatch.Contracts/
COPY src/Services/Alert/EnviroWatch.Alert.Worker/EnviroWatch.Alert.Worker.csproj src/Services/Alert/EnviroWatch.Alert.Worker/
RUN dotnet restore src/Services/Alert/EnviroWatch.Alert.Worker/EnviroWatch.Alert.Worker.csproj

COPY src/BuildingBlocks/ src/BuildingBlocks/
COPY src/Services/Alert/EnviroWatch.Alert.Worker/ src/Services/Alert/EnviroWatch.Alert.Worker/
RUN dotnet publish src/Services/Alert/EnviroWatch.Alert.Worker/EnviroWatch.Alert.Worker.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV DOTNET_ENVIRONMENT=Production
ENTRYPOINT ["dotnet", "EnviroWatch.Alert.Worker.dll"]
