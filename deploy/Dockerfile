# Weave CoWork server: bun builds the web app, dotnet publishes the server, a non-root user runs it.

# bun's own image (oven/bun on Docker Hub), through Google's anonymous pull-through mirror of Docker Hub: Docker Hub's sign-in
# refused the shared CI runners on 16 Dec 2026, and nothing here needs it. The build also uses only what the Dockerfile
# frontend built into BuildKit (and buildah) understands, so it names no external one (no "# syntax=" line).
FROM mirror.gcr.io/oven/bun:1 AS web
WORKDIR /src/web
COPY web/package.json web/bun.lock* ./
RUN bun install --frozen-lockfile || bun install
COPY web/ ./
# vite.config.ts writes to ../src/CoWork.Server/wwwroot
RUN bun run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY CoWork.slnx ./
# The build files every project shares (OneNewline.props and its BannedSymbols.txt, and any Directory.Build.*), before
# the restore: they add packages. A pattern with no match copies nothing.
COPY src/*.props src/*.targets src/*.txt src/
COPY src/CoWork.Contracts/*.csproj src/CoWork.Contracts/
COPY src/CoWork.Server/*.csproj src/CoWork.Server/
# one runtime's build (linux-x64 or linux-arm64, as the image's): only its native libraries go in the image (ONNX Runtime's are 35 MB each)
RUN case "$(dpkg --print-architecture)" in arm64) echo linux-arm64 ;; *) echo linux-x64 ;; esac > /rid \
 && dotnet restore src/CoWork.Server/CoWork.Server.csproj -r "$(cat /rid)"
COPY src/CoWork.Contracts/ src/CoWork.Contracts/
COPY src/CoWork.Server/ src/CoWork.Server/
COPY --from=web /src/src/CoWork.Server/wwwroot/ src/CoWork.Server/wwwroot/
# the tool verbs the server shares with the web app (ToolTitles.cs embeds them)
COPY web/src/components/threads/tool-verbs.json web/src/components/threads/
# which version this is (Hosting): the build has no .git, so it's given the commit and its date (see docker-compose.yml)
ARG COWORK_COMMIT=""
ARG COWORK_COMMIT_DATE=""
RUN dotnet publish src/CoWork.Server/CoWork.Server.csproj -c Release -r "$(cat /rid)" --self-contained false -o /app --no-restore \
    -p:CoWorkCommit="$COWORK_COMMIT" -p:CoWorkCommitDate="$COWORK_COMMIT_DATE"
# The library's embedding model (bge-small-en-v1.5, MIT; src/CoWork.Server/Library/Vectors/EmbeddingModel.cs pins its source and SHA-256s, and a
# test checks these lines against it), fetched here so a server from this image never fetches it
RUN mkdir -p /models/bge-small-en-v1.5 && cd /models/bge-small-en-v1.5 \
 && curl -fsSL -o model_quantized.onnx https://huggingface.co/Xenova/bge-small-en-v1.5/resolve/ea104dacec62c0de699686887e3f920caeb4f3e3/onnx/model_quantized.onnx \
 && curl -fsSL -o vocab.txt https://huggingface.co/Xenova/bge-small-en-v1.5/resolve/ea104dacec62c0de699686887e3f920caeb4f3e3/vocab.txt \
 && printf '%s  %s\n' 6c9c6101a956d62dfb5e7190c538226c0c5bb9cb27b651234b6df063ee7dbfe4 model_quantized.onnx 07eced375cec144d27c900241f3e339478dec958f92fddbc551f295c992038a3 vocab.txt | sha256sum -c -

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG COWORK_COMMIT=""
ARG COWORK_COMMIT_DATE=""
LABEL org.opencontainers.image.revision="$COWORK_COMMIT" org.opencontainers.image.created="$COWORK_COMMIT_DATE"
WORKDIR /app
COPY --from=build /app ./
COPY --from=build /models /app/models
RUN useradd --system --uid 10001 --create-home cowork && mkdir -p /data && chown cowork /data
USER cowork
ENV COWORK_DATA=/data ASPNETCORE_URLS=http://0.0.0.0:5880 COWORK_LIBRARY__MODELS=/app/models
VOLUME /data
EXPOSE 5880
ENTRYPOINT ["dotnet", "CoWork.Server.dll"]
