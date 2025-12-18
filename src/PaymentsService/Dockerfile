FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY src/Shared/Shared.csproj src/Shared/
COPY src/PaymentsService/PaymentsService.csproj src/PaymentsService/
RUN dotnet restore src/PaymentsService/PaymentsService.csproj

COPY src/Shared/ src/Shared/
COPY src/PaymentsService/ src/PaymentsService/
RUN dotnet publish src/PaymentsService/PaymentsService.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:9.0
RUN apt-get update && apt-get install -y curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 8080
ENTRYPOINT ["dotnet", "PaymentsService.dll"]


