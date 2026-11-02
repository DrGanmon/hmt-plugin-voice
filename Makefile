.PHONY: build test git-check audit
# Builds the wake word app (TPK) and the voice service, then the signed plugin package.
build:
	python3 tools/build.py
# Selftest of the built voice service (make build first): AEC, cue plans, assistant client.
test:
	DOTNET_ROLL_FORWARD=Major ../local/toolchain/dotnet/dotnet ../local/build/echo/EchoProbe.dll --selftest
git-check:
	python3 sdk/tools/git_guard.py --staged
audit:
	python3 sdk/tools/security_audit.py
