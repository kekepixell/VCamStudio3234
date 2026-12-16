cmake_minimum_required(VERSION 3.15)
project(VCamStudio LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
# CRT estática: el DLL lo carga el servicio Frame Server y no debe depender de redistribuibles de VC++
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded")

add_library(VCamSource SHARED
    src/source/dllmain.cpp
    src/source/MediaSource.cpp
    src/source/MediaStream.cpp
    src/source/SharedFrame.cpp
    src/source/Convert.cpp
    src/source/VCamSource.def)
target_compile_definitions(VCamSource PRIVATE UNICODE _UNICODE)
target_link_libraries(VCamSource PRIVATE mfplat mf mfuuid mfsensorgroup ole32 oleaut32 winmm advapi32)

add_executable(VCamHelper src/helper/helper.cpp)
target_compile_definitions(VCamHelper PRIVATE UNICODE _UNICODE)
target_link_libraries(VCamHelper PRIVATE mfplat mf mfuuid mfsensorgroup ole32 shell32 advapi32)
target_link_options(VCamHelper PRIVATE "/MANIFESTUAC:level='requireAdministrator' uiAccess='false'")
