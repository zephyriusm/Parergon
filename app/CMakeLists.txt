# The repository root owns the C++ build, runtime staging, and final app output.
# Keep managed project references on the SDK's per-project artifact paths so a
# test build can resolve the existing app assembly without rebuilding it.
set(_parergon_managed_project "${CMAKE_CURRENT_SOURCE_DIR}/Parergon.App.csproj")
set(_parergon_dotnet_arguments
    --configuration "$<CONFIG>"
    "-p:PlatformTarget=${PARERGON_DOTNET_PLATFORM_TARGET}"
    "-p:DefaultAppHostRuntimeIdentifier=${PARERGON_RUNTIME_IDENTIFIER}"
    "-p:Version=${CMAKE_PROJECT_VERSION}"
    --verbosity minimal
)

# These targets intentionally run dotnet on every request. MSBuild remains
# responsible for incremental C# compilation and generated resource changes.
add_custom_target(parergon_managed
    COMMAND "${CMAKE_COMMAND}"
        "-DPARERGON_CLEAN_ROOT=${CMAKE_BINARY_DIR}"
        "-DPARERGON_CLEAN_TARGET=${PARERGON_MANAGED_OUTPUT_DIR}"
        -P "${CMAKE_SOURCE_DIR}/cmake/CleanOutputDirectory.cmake"
    COMMAND "${PARERGON_DOTNET_EXECUTABLE}" build
        "${_parergon_managed_project}"
        ${_parergon_dotnet_arguments}
        --artifacts-path "${PARERGON_DOTNET_ARTIFACTS_DIR}"
    WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
    COMMENT "Building Parergon managed application"
    USES_TERMINAL
    VERBATIM
)

set(_parergon_self_contained false)
set(_parergon_publish_arguments
    "-p:PublishSingleFile=true"
)
if(PARERGON_SELF_CONTAINED)
    set(_parergon_self_contained true)
    list(APPEND _parergon_publish_arguments
        "-p:EnableCompressionInSingleFile=true"
    )
endif()
if(PARERGON_RUNTIME_IDENTIFIER MATCHES "^win-")
    # Windows 便携发布将 .NET/SkiaSharp/ANGLE 原生依赖内嵌自解压，保持根目录极简；
    # macOS/Linux 保持外部原生库以兼容 Apple 代码签名公证与系统包布局。
    list(APPEND _parergon_publish_arguments
        "-p:IncludeNativeLibrariesForSelfExtract=true"
    )
else()
    list(APPEND _parergon_publish_arguments
        "-p:IncludeNativeLibrariesForSelfExtract=false"
    )
endif()
if(PARERGON_ENABLE_PACKAGING)
    set(PARERGON_PUBLISH_MANIFEST "${CMAKE_BINARY_DIR}/packaging/$<CONFIG>.files" PARENT_SCOPE)
    set(PARERGON_PUBLISH_RUNTIMECONFIG
        "${CMAKE_BINARY_DIR}/packaging/$<CONFIG>.runtimeconfig.json" PARENT_SCOPE)
    list(APPEND _parergon_publish_arguments
        "-p:ParergonPublishManifest=${CMAKE_BINARY_DIR}/packaging/$<CONFIG>.files"
        "-p:ParergonPublishRuntimeConfig=${CMAKE_BINARY_DIR}/packaging/$<CONFIG>.runtimeconfig.json")
endif()

add_custom_target(parergon_managed_publish
    COMMAND "${CMAKE_COMMAND}"
        "-DPARERGON_CLEAN_ROOT=${CMAKE_BINARY_DIR}"
        "-DPARERGON_CLEAN_TARGET=${PARERGON_MANAGED_PUBLISH_OUTPUT_DIR}"
        -P "${CMAKE_SOURCE_DIR}/cmake/CleanOutputDirectory.cmake"
    COMMAND "${PARERGON_DOTNET_EXECUTABLE}" publish
        "${_parergon_managed_project}"
        ${_parergon_dotnet_arguments}
        ${_parergon_publish_arguments}
        --artifacts-path "${PARERGON_DOTNET_PUBLISH_ARTIFACTS_DIR}"
        --runtime "${PARERGON_RUNTIME_IDENTIFIER}"
        --self-contained "${_parergon_self_contained}"
        --output "${PARERGON_MANAGED_PUBLISH_OUTPUT_DIR}"
    WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
    COMMENT "Publishing Parergon managed application for ${PARERGON_RUNTIME_IDENTIFIER}"
    USES_TERMINAL
    VERBATIM
)

if(BUILD_TESTING)
    add_custom_target(parergon_tests_build
        COMMAND "${CMAKE_COMMAND}"
            "-DPARERGON_CLEAN_ROOT=${CMAKE_BINARY_DIR}"
            "-DPARERGON_CLEAN_TARGET=${PARERGON_TEST_OUTPUT_DIR}"
            -P "${CMAKE_SOURCE_DIR}/cmake/CleanOutputDirectory.cmake"
        COMMAND "${CMAKE_COMMAND}"
            "-DPARERGON_CLEAN_ROOT=${CMAKE_BINARY_DIR}"
            "-DPARERGON_CLEAN_TARGET=${PARERGON_UPDATES_TEST_OUTPUT_DIR}"
            -P "${CMAKE_SOURCE_DIR}/cmake/CleanOutputDirectory.cmake"
        COMMAND "${PARERGON_DOTNET_EXECUTABLE}" build
            "${CMAKE_SOURCE_DIR}/tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj"
            ${_parergon_dotnet_arguments}
            --artifacts-path "${PARERGON_DOTNET_ARTIFACTS_DIR}"
            --no-dependencies
        COMMAND "${PARERGON_DOTNET_EXECUTABLE}" build
            "${CMAKE_SOURCE_DIR}/tests/Parergon.Updates.Tests/Parergon.Updates.Tests.csproj"
            ${_parergon_dotnet_arguments}
            --artifacts-path "${PARERGON_DOTNET_ARTIFACTS_DIR}"
            --no-dependencies
        WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
        COMMENT "Building Parergon managed tests"
        USES_TERMINAL
        VERBATIM
    )
    add_dependencies(parergon_tests_build parergon_managed)
endif()
