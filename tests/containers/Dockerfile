# Local Linux QA only. vFileCenter production targets Azure App Service/PaaS.
# Build from the repository root: docker build -f tests/containers/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk@sha256:8c6edfb26c85153f236d26efebd9ad349aec403583f343f201ee67838b23658d AS build
WORKDIR /src
COPY global.json Directory.Build.targets LICENSE NOTICE VehicleVision.Internal.vFileCenter.sln ./
COPY src/ ./src/
COPY external/ ./external/
COPY tests/ ./tests/
RUN dotnet publish src/VehicleVision.Internal.vFileCenter/VehicleVision.Internal.vFileCenter.csproj \
    --configuration Release -p:PublishReadyToRun=false --output /out

FROM build AS verification
COPY deploy/sql/ ./deploy/sql/
RUN dotnet test VehicleVision.Internal.vFileCenter.sln --configuration Release \
    -p:PublishReadyToRun=false --nologo

FROM mcr.microsoft.com/dotnet/aspnet@sha256:aac50ceef10391e78a899e3d2ccd00bbafa2dcb56ccf4586cbccf00edb84fc21
WORKDIR /app
COPY --from=build /out/ ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    FILECENTER_DATA_ROOT=/var/lib/vfilecenter \
    DOTNET_EnableDiagnostics=0
USER root
RUN mkdir -p /var/lib/vfilecenter && chown app:app /var/lib/vfilecenter && chmod 0700 /var/lib/vfilecenter
USER app
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=10s --start-period=60s --retries=3 \
    CMD ["dotnet", "VehicleVision.Internal.vFileCenter.dll", "--health-check"]
ENTRYPOINT ["dotnet", "VehicleVision.Internal.vFileCenter.dll"]
CMD ["--web", "--urls", "http://0.0.0.0:8080"]
