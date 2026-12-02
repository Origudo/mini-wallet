# syntax=docker/dockerfile:1

# One Dockerfile builds every application process. The project is selected with the
# PROJECT build argument (for example src/Wallet/Wallet.Api), so the APIs and workers
# share the same toolchain, restore and publish steps.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src
COPY . .
RUN dotnet restore "$PROJECT"
RUN dotnet publish "$PROJECT" --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

# One-shot database migration runner. The project is built while the image is built and
# the tool runs with --no-build, so the container only opens a connection and applies the
# migrations. The project is supplied as the container command.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS migrations
ARG PROJECT
WORKDIR /src
COPY . .
RUN dotnet restore "$PROJECT" \
 && dotnet build "$PROJECT" --configuration Debug --no-restore \
 && dotnet tool install --global dotnet-ef --version 10.0.3
ENV PATH="${PATH}:/root/.dotnet/tools"
ENTRYPOINT ["dotnet", "ef", "database", "update", "--no-build", "--project"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
# The assembly to run is supplied by the compose service command.
ENTRYPOINT ["dotnet"]
