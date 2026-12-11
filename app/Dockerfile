# Build + test the Windows exe in a container. From the repo root:
#   docker build -f app/Dockerfile --target export --output dist .
# The build fails if the tests fail. Result: dist/PoeNotifier.exe
FROM mono:6.12 AS build
WORKDIR /src
COPY app/src app/src
COPY app/tests app/tests
COPY test/fixtures test/fixtures
RUN mkdir /out \
 && mcs -nologo -target:exe -out:/out/tests.exe -r:System.Net.Http.dll \
        app/src/LogParser.cs app/src/Settings.cs app/src/Notifier.cs app/tests/Tests.cs \
 && mono /out/tests.exe test/fixtures/client-fragment.txt \
 && mcs -nologo -target:winexe -out:/out/PoeNotifier.exe \
        -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Net.Http.dll \
        app/src/*.cs

FROM scratch AS export
COPY --from=build /out/PoeNotifier.exe /
