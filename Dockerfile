# DeckBuilder API + web app in one container.
# Build the card index first (dotnet run --project src/DeckBuilder.Cli -- data build) and copy it to
# src/DeckBuilder.Web/wwwroot/data, or mount it at /app/wwwroot/data at run time.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/DeckBuilder.Api -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080 \
    ForwardedHeaders__Enabled=true \
    ConnectionStrings__Default="Data Source=/app/App_Data/deckbuilder.db"
VOLUME ["/app/App_Data"]
EXPOSE 8080
ENTRYPOINT ["dotnet", "DeckBuilder.Api.dll"]
