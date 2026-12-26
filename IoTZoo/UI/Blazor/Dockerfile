#See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.


FROM node:24-alpine AS esp-web-tools
WORKDIR /tmp
RUN npm pack esp-web-tools@10.5.2 && tar -xzf esp-web-tools-10.5.2.tgz && mkdir -p /vendor/esp-web-tools && cp -R package/dist /vendor/esp-web-tools/dist && cp package/LICENSE /vendor/esp-web-tools/LICENSE

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
WORKDIR /app
EXPOSE 8080
EXPOSE 8081
EXPOSE 8267/tcp

# https://blog.devgenius.io/net-core-tip-1-beware-of-timezones-across-platforms-like-windows-os-and-linux-docker-containers-9fd3287b1e16
RUN apt-get update && apt-get install -y --no-install-recommends tzdata python3 python3-venv python3-pip && python3 -m venv /opt/esptool && /opt/esptool/bin/pip install --no-cache-dir esptool==4.8.1 && /opt/esptool/bin/esptool.py version && rm -rf /var/lib/apt/lists/*
ENV TZ="Europe/Berlin"
ENV PATH="/opt/esptool/bin:${PATH}"


FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
RUN apt-get update && apt-get install -y --no-install-recommends git python3 python3-venv python3-pip && python3 -m venv /opt/platformio && /opt/platformio/bin/pip install --no-cache-dir platformio && rm -rf /var/lib/apt/lists/*

COPY ["IoTZoo/UI/Blazor/IotZoo.csproj", "IoTZoo/UI/Blazor/"]
COPY ["IoTZoo/Domain/Domain.csproj", "IoTZoo/Domain/"]
COPY ["IoTZoo/Infrastructure/Infrastructure.csproj", "IoTZoo/Infrastructure/"]
COPY ["IoTZoo/SunriseCalculator/SunriseAndSunset.csproj", "IoTZoo/SunriseCalculator/"]
COPY ["Esp32Client/Microcontroller/platformio.ini", "Esp32Client/Microcontroller/"]
RUN dotnet restore "./IoTZoo/UI/Blazor/IotZoo.csproj"
COPY . .
RUN printf '%s\n' \
    '#include <Arduino.h>' \
    'const char* ssid = "";' \
    'const char* password = "";' \
    'const String MqttBrokerIpFallback = "";' \
    'unsigned short MqttBrokerPortFallback = 1883;' \
    'const String MqttUserName = "";' \
    'const String MqttPassword = "";' \
    'const String ProjectNameFallback = "";' \
    > /src/Esp32Client/Microcontroller/include/ConnectionSettings.hpp
RUN /opt/platformio/bin/pio run -d /src/Esp32Client/Microcontroller -e esp32dev
RUN set -eu; firmware="/src/Esp32Client/Microcontroller/.pio/build/esp32dev"; output="/src/IoTZoo/UI/Blazor/wwwroot/firmware/esp32dev"; mkdir -p "$output"; cp "$firmware/bootloader.bin" "$output/bootloader.bin"; cp "$firmware/partitions.bin" "$output/partitions.bin"; cp "$firmware/firmware.bin" "$output/firmware.bin"; boot_app0="$(find /root/.platformio -type f -name boot_app0.bin -print -quit)"; test -n "$boot_app0"; cp "$boot_app0" "$output/boot_app0.bin"
COPY --from=esp-web-tools /vendor/esp-web-tools /src/IoTZoo/UI/Blazor/wwwroot/vendor/esp-web-tools
WORKDIR "/src/IoTZoo/UI/Blazor"
RUN dotnet build "./IotZoo.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./IotZoo.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
RUN mkdir -p /app/Database/Data
VOLUME ["/app/Database/Data"]
ENTRYPOINT ["dotnet", "IotZoo.dll"]