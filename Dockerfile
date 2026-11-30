FROM node:22-bookworm-slim AS frontend
WORKDIR /src
COPY package*.json ./
RUN npm ci
COPY . .
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS publish
WORKDIR /src
COPY WebApplication1.csproj ./
RUN dotnet restore WebApplication1.csproj
COPY . .
COPY --from=frontend /src/wwwroot/ai ./wwwroot/ai
RUN dotnet publish WebApplication1.csproj --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production \
    PORT=10000 \
    DOTNET_RUNNING_IN_CONTAINER=true
RUN mkdir -p /var/data && chown "$APP_UID:$APP_UID" /var/data
COPY --from=publish --chown=$APP_UID:$APP_UID /app/publish ./
USER $APP_UID
EXPOSE 10000
ENTRYPOINT ["sh", "-c", "exec dotnet WebApplication1.dll --urls http://0.0.0.0:$PORT"]
