.PHONY: copy_dll copy_patcher

copy_dll:
	dotnet msbuild NineKings.csproj -t:copy_dll -p:Configuration=Debug -nologo -v:m

copy_patcher:
	dotnet msbuild IMGUIModule.Il2Cpp.CoreCLR.Patcher/IMGUIModule.Il2Cpp.CoreCLR.Patcher.csproj -t:copy_patcher -p:Configuration=Debug -nologo -v:m
