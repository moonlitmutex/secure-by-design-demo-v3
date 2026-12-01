FROM mcr.microsoft.com/dotnet/sdk:10.0.404 AS build
WORKDIR /src
COPY . .
RUN dotnet publish SupportTickets.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0.15 AS final
WORKDIR /app
COPY --from=build /app/publish .
# The database lives in /data so the non-root user can write it.
RUN mkdir /data && chown $APP_UID /data
ENV ASPNETCORE_HTTP_PORTS=8080
ENV ConnectionStrings__TicketDb="Data Source=/data/tickets.db"
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "SupportTickets.dll"]
