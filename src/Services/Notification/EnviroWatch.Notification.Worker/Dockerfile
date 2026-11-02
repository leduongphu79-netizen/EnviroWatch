FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props global.json ./
COPY src/BuildingBlocks/EnviroWatch.Common/EnviroWatch.Common.csproj src/BuildingBlocks/EnviroWatch.Common/
COPY src/BuildingBlocks/EnviroWatch.Contracts/EnviroWatch.Contracts.csproj src/BuildingBlocks/EnviroWatch.Contracts/
COPY src/Services/Notification/EnviroWatch.Notification.Worker/EnviroWatch.Notification.Worker.csproj src/Services/Notification/EnviroWatch.Notification.Worker/
RUN dotnet restore src/Services/Notification/EnviroWatch.Notification.Worker/EnviroWatch.Notification.Worker.csproj

COPY src/BuildingBlocks/ src/BuildingBlocks/
COPY src/Services/Notification/EnviroWatch.Notification.Worker/ src/Services/Notification/EnviroWatch.Notification.Worker/
RUN dotnet publish src/Services/Notification/EnviroWatch.Notification.Worker/EnviroWatch.Notification.Worker.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV DOTNET_ENVIRONMENT=Production
ENTRYPOINT ["dotnet", "EnviroWatch.Notification.Worker.dll"]
