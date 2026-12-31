# Build and test ElasticTools inside a container. Compose runs this image against the
# Elasticsearch service; building it on its own (docker build .) only needs the source.
#
# Deliberately the GA SDK rather than whatever is installed on the maintainer's machine,
# so a release is not validated by a preview toolchain nobody else has.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restored from project files alone so a source-only change reuses this layer.
COPY Directory.Build.props ElasticTools.sln ./
COPY ElasticTools/ElasticTools.csproj ElasticTools/
COPY ELKTests/ELKTests.csproj ELKTests/
RUN dotnet restore ElasticTools.sln

COPY . .
RUN dotnet build ElasticTools.sln -c Release --no-restore

FROM build AS pack
RUN dotnet pack ElasticTools/ElasticTools.csproj -c Release --no-build -o /packages

# The suite talks to a real cluster, so it runs as the container command rather than as a
# build stage: a pinned tag would otherwise bake integration results into the image.
# No extra packages here: the SDK image already ships curl, verified inside a running container.
FROM build AS test

ENV ELASTIC_URL=http://elasticsearch:9200 \
    ELASTIC_USER=elastic \
    ELASTIC_PASS=citestpassword

CMD ["bash", "-c", "until curl -fsS \"$ELASTIC_URL/_cluster/health?wait_for_status=yellow&timeout=10s\" -u \"$ELASTIC_USER:$ELASTIC_PASS\" >/dev/null; do echo waiting for Elasticsearch; sleep 5; done; dotnet test ElasticTools.sln -c Release --no-build"]
