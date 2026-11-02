FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props global.json ./
COPY src/BuildingBlocks/EnviroWatch.Common/EnviroWatch.Common.csproj src/BuildingBlocks/EnviroWatch.Common/
COPY src/BuildingBlocks/EnviroWatch.Contracts/EnviroWatch.Contracts.csproj src/BuildingBlocks/EnviroWatch.Contracts/
COPY src/Services/Environmental/EnviroWatch.Environmental.Api/EnviroWatch.Environmental.Api.csproj src/Services/Environmental/EnviroWatch.Environmental.Api/
RUN dotnet restore src/Services/Environmental/EnviroWatch.Environmental.Api/EnviroWatch.Environmental.Api.csproj

COPY src/BuildingBlocks/ src/BuildingBlocks/
COPY src/Services/Environmental/EnviroWatch.Environmental.Api/ src/Services/Environmental/EnviroWatch.Environmental.Api/
RUN dotnet publish src/Services/Environmental/EnviroWatch.Environmental.Api/EnviroWatch.Environmental.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "EnviroWatch.Environmental.Api.dll"]
