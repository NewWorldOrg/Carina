ARG DOTNET_VERSION=11.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS ffmpeg-build
ARG ARIBCAPTION_TAG=v1.1.2
ARG ARIBCAPTION_COMMIT=c64c23b8905ba514b87c9789269e9f66f949ffe0
ARG FFMPEG_VERSION=6.1.6
ARG FFMPEG_SHA256=d4fcb164028dd3beee5d92c0ac72e46aac6973c75ea12dc14de07bf8f407370a
ARG NV_CODEC_HEADERS_VERSION=n12.1.14.0
ARG NV_CODEC_HEADERS_SHA256=2fefaa227d2a3b4170797796425a59d1dd2ed5fd231db9b4244468ba327acd0b
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        ca-certificates cmake curl g++ gcc git make nasm patch pkg-config xz-utils \
        libdrm-dev libfontconfig-dev libfreetype-dev libva-dev libx264-dev zlib1g-dev \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /src
RUN git clone --depth 1 --branch "${ARIBCAPTION_TAG}" \
        https://github.com/xqq/libaribcaption.git libaribcaption \
    && test "$(git -C libaribcaption rev-parse HEAD)" = "${ARIBCAPTION_COMMIT}" \
    && cmake -S libaribcaption -B aribcaption-build -DCMAKE_BUILD_TYPE=Release \
        -DARIBCC_SHARED_LIBRARY=ON -DARIBCC_USE_FONTCONFIG=ON -DARIBCC_USE_FREETYPE=ON -DARIBCC_BUILD_TESTS=OFF \
    && cmake --build aribcaption-build -j"$(nproc)" \
    && cmake --install aribcaption-build --prefix /usr/local
RUN curl -fsSL -o "nv-codec-headers-${NV_CODEC_HEADERS_VERSION}.tar.gz" \
        "https://github.com/FFmpeg/nv-codec-headers/archive/refs/tags/${NV_CODEC_HEADERS_VERSION}.tar.gz" \
    && echo "${NV_CODEC_HEADERS_SHA256}  nv-codec-headers-${NV_CODEC_HEADERS_VERSION}.tar.gz" | sha256sum -c - \
    && tar xzf "nv-codec-headers-${NV_CODEC_HEADERS_VERSION}.tar.gz" \
    && make -C "nv-codec-headers-${NV_CODEC_HEADERS_VERSION}" PREFIX=/usr/local install \
    && mkdir -p /out/notices/nv-codec-headers/source \
    && sed -n '/^\/\*/,/^ \*\//p' "nv-codec-headers-${NV_CODEC_HEADERS_VERSION}/include/ffnvcodec/nvEncodeAPI.h" \
        | sed -n '1,/^ \*\//p' > /out/notices/nv-codec-headers/LICENSE \
    && grep -q 'Permission is hereby granted' /out/notices/nv-codec-headers/LICENSE \
    && cp "nv-codec-headers-${NV_CODEC_HEADERS_VERSION}.tar.gz" "nv-codec-headers-${NV_CODEC_HEADERS_VERSION}/README" \
        /out/notices/nv-codec-headers/source/
COPY patches/ffmpeg-aribcaption-erase-on-clear.patch patches/ffmpeg-copyts-drop-audio-before-any-timestamp.patch /src/patches/
RUN curl -fsSLO "https://ffmpeg.org/releases/ffmpeg-${FFMPEG_VERSION}.tar.xz" \
    && echo "${FFMPEG_SHA256}  ffmpeg-${FFMPEG_VERSION}.tar.xz" | sha256sum -c - \
    && tar xf "ffmpeg-${FFMPEG_VERSION}.tar.xz" \
    && cd "ffmpeg-${FFMPEG_VERSION}" \
    && patch -p1 --fuzz=0 < /src/patches/ffmpeg-aribcaption-erase-on-clear.patch \
    && patch -p1 --fuzz=0 < /src/patches/ffmpeg-copyts-drop-audio-before-any-timestamp.patch \
    && PKG_CONFIG_PATH=/usr/local/lib/pkgconfig ./configure --prefix=/usr/local \
        --disable-doc --disable-debug --disable-ffplay \
        --enable-gpl --enable-libx264 --enable-vaapi --enable-libdrm \
        --enable-ffnvcodec --enable-nvenc \
        --enable-libaribcaption --enable-libfreetype --enable-libfontconfig \
    && make -j"$(nproc)" \
    && make install \
    && mkdir -p /out/ffmpeg/bin /out/ffmpeg/lib \
    && cp /usr/local/bin/ffmpeg /usr/local/bin/ffprobe /out/ffmpeg/bin/ \
    && cp -P /usr/local/lib/libaribcaption.so* /out/ffmpeg/lib/ \
    && mkdir -p /out/notices/ffmpeg/source /out/notices/libaribcaption \
    && cp COPYING.GPLv2 COPYING.LGPLv2.1 LICENSE.md /out/notices/ffmpeg/ \
    && cp "/src/ffmpeg-${FFMPEG_VERSION}.tar.xz" /src/patches/ffmpeg-aribcaption-erase-on-clear.patch \
        /src/patches/ffmpeg-copyts-drop-audio-before-any-timestamp.patch /out/notices/ffmpeg/source/ \
    && sed -n 's/^#define FFMPEG_CONFIGURATION "\(.*\)"$/\1/p' config.h | tr ' ' '\n' > /out/notices/ffmpeg/source/configure-options.txt \
    && test -s /out/notices/ffmpeg/source/configure-options.txt \
    && cp /src/libaribcaption/LICENSE /out/notices/libaribcaption/

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS denpa-font
ARG DENPA_FONT_VERSION=v3.2
ARG DENPA_FONT_SHA256=c20f77bdad691223c50c43609df4b4e87916bfdc7d29fe7c4690f2fd6e72414c
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /src/denpa-font
RUN curl -fsSLO "https://github.com/NewWorldOrg/denpa-font/releases/download/${DENPA_FONT_VERSION}/denpa-font.ttf" \
    && curl -fsSLO "https://github.com/NewWorldOrg/denpa-font/releases/download/${DENPA_FONT_VERSION}/SHA256SUMS" \
    && grep ' denpa-font.ttf$' SHA256SUMS | sha256sum -c - \
    && echo "${DENPA_FONT_SHA256}  denpa-font.ttf" | sha256sum -c - \
    && mkdir -p /out/fonts/denpa-font \
    && cp denpa-font.ttf /out/fonts/denpa-font/

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS whisper-model
ARG WHISPER_MODEL_REVISION=5359861c739e955e79d9a303bcbc70fb988958b1
ARG WHISPER_MODEL_SHA256=394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2
ARG WHISPER_MODEL_LICENSE_COMMIT=31243bad24cc746f07d4c8bfdd2d974872cb1803
ARG WHISPER_MODEL_LICENSE_SHA256=b5d65a59060e68c4ff940e1eddfa6f94b2d68fdf58ed7f4dd57721c997e35e9d
RUN mkdir -p /out/model/opt/whisper /out/notices/whisper-model \
    && curl -fsSL --retry 3 -o /out/model/opt/whisper/ggml-large-v3-turbo-q5_0.bin \
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/${WHISPER_MODEL_REVISION}/ggml-large-v3-turbo-q5_0.bin" \
    && echo "${WHISPER_MODEL_SHA256}  /out/model/opt/whisper/ggml-large-v3-turbo-q5_0.bin" | sha256sum -c - \
    && curl -fsSL --retry 3 -o /out/notices/whisper-model/LICENSE \
        "https://raw.githubusercontent.com/openai/whisper/${WHISPER_MODEL_LICENSE_COMMIT}/LICENSE" \
    && echo "${WHISPER_MODEL_LICENSE_SHA256}  /out/notices/whisper-model/LICENSE" | sha256sum -c - \
    && find /out/model -exec touch -h -d @0 {} +

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS whisper-build
ARG WHISPER_CPP_TAG=v1.9.6
ARG WHISPER_CPP_COMMIT=96ec4d9823e9d0211944172da35f9f29134af990
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates cmake g++ gcc git make \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /src
RUN git clone --depth 1 --branch "${WHISPER_CPP_TAG}" https://github.com/ggml-org/whisper.cpp.git whisper.cpp \
    && test "$(git -C whisper.cpp rev-parse HEAD)" = "${WHISPER_CPP_COMMIT}" \
    && cmake -S whisper.cpp -B whisper-build -DCMAKE_BUILD_TYPE=Release \
        -DBUILD_SHARED_LIBS=ON -DGGML_BACKEND_DL=ON -DGGML_CPU_ALL_VARIANTS=ON -DGGML_NATIVE=OFF -DGGML_OPENMP=OFF \
        -DWHISPER_BUILD_TESTS=OFF -DWHISPER_BUILD_SERVER=OFF \
        -DCMAKE_BUILD_WITH_INSTALL_RPATH=ON '-DCMAKE_INSTALL_RPATH=$ORIGIN' \
    && cmake --build whisper-build -j"$(nproc)" \
    && mkdir -p /out/whisper /out/notices/whisper.cpp \
    && find whisper-build \( -name 'libggml*.so*' -o -name 'libwhisper.so*' \) -exec cp -P {} /out/whisper/ \; \
    && cp whisper-build/bin/whisper-cli /out/whisper/ \
    && cp whisper.cpp/LICENSE /out/notices/whisper.cpp/

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS app-build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Carina.Domain/Carina.Domain.csproj src/Carina.Domain/
COPY src/Carina.Broadcast/Carina.Broadcast.csproj src/Carina.Broadcast/
COPY src/Carina.Infrastructure/Carina.Infrastructure.csproj src/Carina.Infrastructure/
COPY src/Carina.Api/Carina.Api.csproj src/Carina.Api/
COPY src/Carina.Db/Carina.Db.csproj src/Carina.Db/
RUN dotnet restore src/Carina.Api/Carina.Api.csproj \
    && dotnet restore src/Carina.Db/Carina.Db.csproj
COPY src/ src/
RUN dotnet publish src/Carina.Api/Carina.Api.csproj -c Release --no-restore -o /out/app \
    && dotnet publish src/Carina.Db/Carina.Db.csproj -c Release --no-restore -o /out/db

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS notices-tools
RUN apt-get update \
    && apt-get install -y --no-install-recommends jq \
    && rm -rf /var/lib/apt/lists/*

FROM notices-tools AS app-notices
COPY docker/notices/ /notices/
RUN --mount=type=bind,from=app-build,source=/root/.nuget/packages,target=/root/.nuget/packages \
    --mount=type=bind,from=app-build,source=/out,target=/run/published \
    /notices/nuget.sh /out/notices app /run/published/app/Carina.Api.deps.json \
    && /notices/nuget.sh /out/notices migrate /run/published/db/Carina.Db.deps.json

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS develop
COPY --from=denpa-font /out/fonts/ /usr/local/share/fonts/
RUN apt-get update \
    && apt-get install -y --no-install-recommends fontconfig fonts-noto-cjk intel-media-va-driver libdrm2 libfreetype6 libva-drm2 libva2 libx264-165 \
    && rm -rf /var/lib/apt/lists/* \
    && fc-cache -f
COPY docker/fonts.conf /etc/fonts/local.conf
COPY --from=ffmpeg-build /out/ffmpeg/bin/ /usr/local/bin/
COPY --from=ffmpeg-build /out/ffmpeg/lib/ /usr/local/lib/
RUN ldconfig
ENV NVIDIA_DRIVER_CAPABILITIES=video,compute,utility

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS runtime-base

FROM runtime-base AS runtime-tools

COPY --link --from=whisper-model /out/model/ /
COPY --from=denpa-font /out/fonts/ /usr/local/share/fonts/
RUN sed 's/^Types: deb$/Types: deb-src/' /etc/apt/sources.list.d/ubuntu.sources > /etc/apt/sources.list.d/ubuntu-src.sources \
    && apt-get update \
    && apt-get install -y --no-install-recommends fontconfig fonts-noto-cjk intel-media-va-driver libdrm2 libfreetype6 libva-drm2 libva2 libx264-165 \
    && mkdir -p /usr/share/doc/carina/x264/source \
    && cd /usr/share/doc/carina/x264/source \
    && apt-get source --download-only "x264=$(dpkg-query -W -f '${source:Version}' libx264-165)" \
    && rm /etc/apt/sources.list.d/ubuntu-src.sources \
    && rm -rf /var/lib/apt/lists/* \
    && fc-cache -f
COPY docker/fonts.conf /etc/fonts/local.conf

COPY --from=ffmpeg-build /out/ffmpeg/bin/ /usr/local/bin/
COPY --from=ffmpeg-build /out/ffmpeg/lib/ /usr/local/lib/
RUN ldconfig
COPY --from=whisper-build /out/whisper/ /opt/whisper/
COPY --from=ffmpeg-build /out/notices/ /usr/share/doc/carina/
COPY --from=whisper-build /out/notices/ /usr/share/doc/carina/
COPY --from=whisper-model /out/notices/ /usr/share/doc/carina/

RUN groupadd --gid 10001 carina \
    && useradd --uid 10001 --gid carina --no-create-home --shell /usr/sbin/nologin carina \
    && install -d -o 10001 -g 10001 -m 0770 /var/lib/carina/keys

FROM runtime-tools AS runtime

WORKDIR /opt/carina
COPY --from=app-build /out/app ./app
COPY --from=app-build /out/db ./db
COPY docker/entrypoint.sh /usr/local/bin/carina

RUN chmod 0755 /usr/local/bin/carina

COPY --from=app-notices /out/notices/ /usr/share/doc/carina/
COPY LICENSE THIRD-PARTY-NOTICES.md /usr/share/doc/carina/
RUN --mount=type=bind,from=app-notices,source=/notices,target=/run/notices \
    --mount=type=bind,from=runtime-base,source=/var/lib/dpkg/status,target=/run/base-dpkg-status \
    /run/notices/check.sh /run/base-dpkg-status

ENV CARINA_ROLE=app \
    CARINA_DRIVER_SOCKET=/run/carina/driver.sock \
    DOTNET_hostBuilder__reloadConfigOnChange=false \
    NVIDIA_DRIVER_CAPABILITIES=video,compute,utility

ENTRYPOINT ["/usr/local/bin/carina"]
