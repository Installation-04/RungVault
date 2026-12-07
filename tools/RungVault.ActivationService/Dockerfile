# Build from the repository root:  docker build -f tools/RungVault.ActivationService/Dockerfile -t rungvault-activation .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/RungVault.Domain src/RungVault.Domain
COPY tools/RungVault.ActivationService tools/RungVault.ActivationService
RUN dotnet publish tools/RungVault.ActivationService -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir -p /data && chown -R app:app /data
USER app
ENV ASPNETCORE_URLS=http://+:8080 Activation__DbPath=/data/activation.db
VOLUME /data
EXPOSE 8080
ENTRYPOINT ["dotnet", "rungvault-activation.dll"]
