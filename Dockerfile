# DeckBuilder API + web app in one container.
# The card index is not baked in: build it (dotnet run --project src/DeckBuilder.Cli -- data build --out ./index)
# and mount it at /app/App_Data/index, or copy it into the image with a COPY line.

FROM node:22-alpine AS web
WORKDIR /web
COPY src/DeckBuilder.Web/package.json src/DeckBuilder.Web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY src/DeckBuilder.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
COPY --from=web /web/dist ./src/DeckBuilder.Api/wwwroot
RUN dotnet publish src/DeckBuilder.Api -c Release -o /app/publish -p:SkipSpaBuild=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080 \
    ForwardedHeaders__Enabled=true \
    ConnectionStrings__Default="Data Source=/app/App_Data/deckbuilder.db" \
    Index__Path=/app/App_Data/index
VOLUME ["/app/App_Data"]
EXPOSE 8080
ENTRYPOINT ["dotnet", "DeckBuilder.Api.dll"]
