# The whole app in one container, for a cloud host that runs one (ADR-0068, docs/DEPLOY.md): the
# API serves the frontend's production build from wwwroot itself, with nginx's security headers
# and caching rules (Hosting/FrontendHosting.cs), so there's one service, one address and no proxy
# between the two. docker-compose keeps nginx and the API apart (ADR-0031).
# Built from the repository's root: docker build -f deploy/Dockerfile .

# The frontend's production build, its page policy checked as in frontend/Dockerfile (ADR-0060).
FROM node:24-slim AS frontend
WORKDIR /frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npx ng build && node scripts/check-csp.mjs dist/frontend/browser/index.html

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY SmartDesk.slnx ./
COPY src/SmartDesk.Domain/SmartDesk.Domain.csproj src/SmartDesk.Domain/
COPY src/SmartDesk.Application/SmartDesk.Application.csproj src/SmartDesk.Application/
COPY src/SmartDesk.Infrastructure/SmartDesk.Infrastructure.csproj src/SmartDesk.Infrastructure/
COPY src/SmartDesk.API/SmartDesk.API.csproj src/SmartDesk.API/
RUN dotnet restore src/SmartDesk.API/SmartDesk.API.csproj
COPY src/ src/
RUN dotnet publish src/SmartDesk.API/SmartDesk.API.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app/publish .
COPY --from=frontend /frontend/dist/frontend/browser ./wwwroot
# The headers each of the app's files gets, from the file nginx reads them from.
COPY frontend/security-headers.conf ./security-headers.conf
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "SmartDesk.API.dll"]
