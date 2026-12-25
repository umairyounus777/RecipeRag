FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY ["RecipeRag.Api/RecipeRag.Api.csproj", "RecipeRag.Api/"]
RUN dotnet restore "RecipeRag.Api/RecipeRag.Api.csproj"
COPY . .
WORKDIR "/src/RecipeRag.Api"
RUN dotnet publish "RecipeRag.Api.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 8080
ENTRYPOINT ["dotnet", "RecipeRag.Api.dll"]
