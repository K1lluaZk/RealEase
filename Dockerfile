# Imagen de RealEase.API
# Construir: docker build -t realease-api .
# Ejecutar:  docker run -p 8080:8080 -e ConnectionStrings__DefaultConnection="..." -e Supabase__Url="..." -e Supabase__Key="..." realease-api
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Copiar primero los .csproj para aprovechar la caché de capas en el restore.
COPY ["RealEase.API/RealEase.API.csproj", "RealEase.API/"]
COPY ["RealEase.Application/RealEase.Application.csproj", "RealEase.Application/"]
COPY ["RealEase.Domain/RealEase.Domain.csproj", "RealEase.Domain/"]
COPY ["RealEase.Infraestructure/RealEase.Infrastructure.csproj", "RealEase.Infraestructure/"]
COPY ["RealEase.Persistence/RealEase.Persistence.csproj", "RealEase.Persistence/"]
RUN dotnet restore "RealEase.API/RealEase.API.csproj"

COPY . .
WORKDIR "/src/RealEase.API"
RUN dotnet publish "RealEase.API.csproj" -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "RealEase.API.dll"]
