FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY CustomizablePWGenerator.csproj ./
RUN dotnet restore CustomizablePWGenerator.csproj
COPY . .
RUN dotnet publish CustomizablePWGenerator.csproj -c Release --no-restore -o /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out ./
ENV ASPNETCORE_HTTP_PORTS=8080 TlsAtProxy=true
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CustomizablePWGenerator.dll"]
