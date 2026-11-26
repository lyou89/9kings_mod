.PHONY: copy_dll

copy_dll:
	dotnet msbuild NineKings.csproj -t:copy_dll -p:Configuration=Debug -nologo -v:m
