# The build runs on the machine's own processor, and the result works on any, so an image for
# a Raspberry Pi can be made on an ordinary PC.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/SonkinRecipes.Core/*.csproj src/SonkinRecipes.Core/
COPY src/SonkinRecipes.Reading/*.csproj src/SonkinRecipes.Reading/
COPY src/SonkinRecipes.UI/*.csproj src/SonkinRecipes.UI/
COPY src/SonkinRecipes.Web/*.csproj src/SonkinRecipes.Web/
COPY src/SonkinRecipes.Server/*.csproj src/SonkinRecipes.Server/
RUN dotnet restore src/SonkinRecipes.Server
COPY src src
RUN dotnet publish src/SonkinRecipes.Server --no-restore -o /app -p:UseAppHost=false && mkdir /data
# The text recognition brings native files for every kind of computer. The image only runs on these.
RUN find /app/runtimes -mindepth 1 -maxdepth 1 ! -name linux-x64 ! -name linux-arm64 ! -name linux ! -name unix -exec rm -r {} +

# Runs the AI models that the server can download. This one comes for the processor that the image is made for.
FROM ghcr.io/ggml-org/llama.cpp:server-b13728@sha256:997afcc08f53e946733e60c3677171103c47cd0d588b68375f30eca3978a5647 AS llama

# Only the program and its libraries. Release packages take their copy from here too.
FROM scratch AS llama-files
COPY --from=llama /app /
COPY --from=llama /usr/lib/*-linux-gnu/libgomp.so.1 /

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build --chown=$APP_UID /data /data
COPY --from=build /app .
COPY --from=llama-files / /llama
ENV DataPath=/data
USER $APP_UID
VOLUME /data
EXPOSE 8080
ENTRYPOINT ["dotnet", "SonkinRecipes.Server.dll"]
