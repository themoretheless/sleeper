.PHONY: all mac mac-app mac-test mac-install win win-clean clean

all: mac

## macOS -------------------------------------------------------------------

mac: mac-app mac-test

mac-app:
	cd macos && ./scripts/build-app.sh release

mac-debug:
	cd macos && ./scripts/build-app.sh debug

mac-test:
	cd macos && swift run sleeper-selftest

mac-install: mac-app
	cd macos && ./scripts/install.sh

## Windows -----------------------------------------------------------------

win:
	cd windows && NUGET_PACKAGES="$$PWD/.nuget" DOTNET_CLI_HOME="$$PWD/.dhome" \
		dotnet build -c Release

win-clean:
	cd windows && rm -rf bin obj dist

## Misc --------------------------------------------------------------------

clean:
	cd macos && rm -rf .build dist
	cd windows && rm -rf bin obj dist
