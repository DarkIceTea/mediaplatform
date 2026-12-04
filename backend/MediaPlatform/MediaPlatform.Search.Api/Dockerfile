FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

COPY ["MediaPlatform.ServiceDefaults/MediaPlatform.ServiceDefaults.csproj", "MediaPlatform.ServiceDefaults/"]
COPY ["MediaPlatform.Contracts/MediaPlatform.Contracts.csproj", "MediaPlatform.Contracts/"]
COPY ["MediaPlatform.Search.Api/MediaPlatform.Search.Api.csproj", "MediaPlatform.Search.Api/"]
RUN dotnet restore "MediaPlatform.Search.Api/MediaPlatform.Search.Api.csproj"

COPY . .
WORKDIR "/src/MediaPlatform.Search.Api"
RUN dotnet publish "MediaPlatform.Search.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app
EXPOSE 8080

COPY --from=build /app/publish .
USER $APP_UID

ENTRYPOINT ["dotnet", "MediaPlatform.Search.Api.dll"]