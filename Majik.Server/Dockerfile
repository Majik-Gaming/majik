# Multi-stage build for Majik.Server. Context = repo root (majik.core/).
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY Majik.Core.SourceGen/ ./Majik.Core.SourceGen/
COPY Majik.Core.Analyzers/ ./Majik.Core.Analyzers/
COPY Majik.DefinitionPack.Tool/ ./Majik.DefinitionPack.Tool/
COPY Majik.DefinitionPack/ ./Majik.DefinitionPack/
COPY Majik.Core/ ./Majik.Core/
COPY Majik.Core.Api/ ./Majik.Core.Api/
COPY Majik.Bot/ ./Majik.Bot/
COPY Majik.Server/ ./Majik.Server/

RUN dotnet restore Majik.Server/Majik.Server.csproj
RUN dotnet publish Majik.Server/Majik.Server.csproj \
      -c Release \
      -o /app/publish \
      --no-restore \
      /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish ./

# The aspnet base image listens on 8080; set ASPNETCORE_URLS to change it.
EXPOSE 8080
ENTRYPOINT ["dotnet", "Majik.Server.dll"]
