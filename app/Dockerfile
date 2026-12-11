# Build + test the Windows exe in a container. From the repo root:
#   docker build -f app/Dockerfile --target export --output dist .
# The build fails if the tests fail. Result: dist/PoeNotifier.exe
# The tests run on Mono, but the shipped exe is compiled against the real .NET Framework 4.8 reference
# assemblies. Mono's own libraries have extra APIs (e.g. string.Split(char, ...)) that don't exist on
# Windows and crash at runtime with MissingMethodException.
FROM mono:6.12 AS build
WORKDIR /src
COPY app/src app/src
COPY app/tests app/tests
COPY test/fixtures test/fixtures
RUN mkdir /out \
 && mcs -nologo -target:exe -out:/out/tests.exe -r:System.Net.Http.dll \
        app/src/LogParser.cs app/src/Settings.cs app/src/Notifier.cs app/tests/Tests.cs \
 && mono /out/tests.exe test/fixtures/client-fragment.txt \
 && R=/usr/lib/mono/4.8-api \
 && mcs -nologo -nostdlib -noconfig -target:winexe -out:/out/PoeNotifier.exe \
        -r:$R/mscorlib.dll -r:$R/System.dll -r:$R/System.Core.dll -r:$R/System.Drawing.dll \
        -r:$R/System.Windows.Forms.dll -r:$R/System.Net.Http.dll -r:$R/Facades/System.Runtime.dll \
        app/src/*.cs

FROM scratch AS export
COPY --from=build /out/PoeNotifier.exe /
