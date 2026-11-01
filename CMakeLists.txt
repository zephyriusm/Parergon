cmake_minimum_required(VERSION 3.25)

project(Parergon VERSION 0.2.2 LANGUAGES C CXX)

option(BUILD_TESTING "Build and run Parergon tests" OFF)
include(CTest)
option(PARERGON_SELF_CONTAINED "Include the .NET runtime in published applications" OFF)
option(PARERGON_ENABLE_PACKAGING "Enable platform installer targets" OFF)
set(PARERGON_OUTPUT_ROOT "${CMAKE_SOURCE_DIR}/build" CACHE PATH
    "Directory for assembled applications and published distributions")
set(PARERGON_TEMPLATE_PREVIEW_SOURCE ""
    CACHE FILEPATH "Optional common master photo for legacy preview catalogs")
set(PARERGON_TEMPLATE_PREVIEW_SOURCE_MANIFEST ""
    CACHE FILEPATH "Optional metadata snapshot for the legacy common master photo")
set(parergon_preview_catalog "${CMAKE_SOURCE_DIR}/assets/template-previews/library-previews.json")
if(PARERGON_TEMPLATE_PREVIEW_SOURCE_MAP STREQUAL "${CMAKE_SOURCE_DIR}/assets/template-previews/sources.json"
        OR PARERGON_TEMPLATE_PREVIEW_SOURCE_MAP STREQUAL "${CMAKE_SOURCE_DIR}/assets/template-previews/template-previews.json")
    set(PARERGON_TEMPLATE_PREVIEW_SOURCE_MAP "${parergon_preview_catalog}" CACHE FILEPATH
        "Template preview photo catalog and generated assets" FORCE)
endif()
set(PARERGON_TEMPLATE_PREVIEW_SOURCE_MAP "${parergon_preview_catalog}"
    CACHE FILEPATH "Template preview photo catalog and generated assets")
set(parergon_default_preview_exiftool "")
if(WIN32)
    set(parergon_default_preview_exiftool "${CMAKE_SOURCE_DIR}/third_party/exiftool-13.59/win_x64/exiftool.exe")
endif()
set(PARERGON_TEMPLATE_PREVIEW_EXIFTOOL "${parergon_default_preview_exiftool}"
    CACHE FILEPATH "ExifTool executable used to read preview source metadata")

if(CMAKE_CONFIGURATION_TYPES)
    set(CMAKE_CONFIGURATION_TYPES Debug Release CACHE STRING
        "Parergon build configurations" FORCE)
else()
    if(NOT CMAKE_BUILD_TYPE)
        set(CMAKE_BUILD_TYPE Debug CACHE STRING "Build configuration" FORCE)
    endif()
endif()
if(CMAKE_BUILD_TYPE AND NOT CMAKE_BUILD_TYPE MATCHES "^(Debug|Release)$")
    message(FATAL_ERROR "Parergon supports the Debug and Release configurations.")
endif()
get_filename_component(PARERGON_OUTPUT_ROOT "${PARERGON_OUTPUT_ROOT}"
    ABSOLUTE BASE_DIR "${CMAKE_SOURCE_DIR}")
foreach(path_variable IN ITEMS PARERGON_TEMPLATE_PREVIEW_SOURCE PARERGON_TEMPLATE_PREVIEW_SOURCE_MANIFEST
        PARERGON_TEMPLATE_PREVIEW_SOURCE_MAP PARERGON_TEMPLATE_PREVIEW_EXIFTOOL)
    if(${path_variable})
        get_filename_component(${path_variable} "${${path_variable}}"
            ABSOLUTE BASE_DIR "${CMAKE_SOURCE_DIR}")
    endif()
endforeach()

find_program(PARERGON_DOTNET_EXECUTABLE NAMES dotnet REQUIRED)
execute_process(
    COMMAND "${PARERGON_DOTNET_EXECUTABLE}" --version
    WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
    RESULT_VARIABLE parergon_dotnet_result
    OUTPUT_VARIABLE parergon_dotnet_version
    ERROR_VARIABLE parergon_dotnet_error
    OUTPUT_STRIP_TRAILING_WHITESPACE
)
if(NOT parergon_dotnet_result EQUAL 0 OR NOT parergon_dotnet_version MATCHES "^10\\.")
    message(FATAL_ERROR
        "Install the .NET 10 SDK selected by global.json.\n${parergon_dotnet_error}")
endif()

# Select the managed architecture from the native toolchain, not the dotnet host.
set(parergon_processor "${CMAKE_SYSTEM_PROCESSOR}")
if(CMAKE_GENERATOR_PLATFORM)
    string(REGEX REPLACE ",.*$" "" parergon_processor "${CMAKE_GENERATOR_PLATFORM}")
elseif(CMAKE_OSX_ARCHITECTURES)
    list(LENGTH CMAKE_OSX_ARCHITECTURES parergon_architecture_count)
    if(NOT parergon_architecture_count EQUAL 1)
        message(FATAL_ERROR "Build each macOS architecture in a separate build directory.")
    endif()
    set(parergon_processor "${CMAKE_OSX_ARCHITECTURES}")
elseif(CMAKE_CXX_COMPILER_ARCHITECTURE_ID)
    set(parergon_processor "${CMAKE_CXX_COMPILER_ARCHITECTURE_ID}")
endif()
string(TOLOWER "${parergon_processor}" parergon_processor)
if(parergon_processor MATCHES "^(amd64|x86_64|x64)$" AND CMAKE_SIZEOF_VOID_P EQUAL 8)
    set(parergon_architecture x64)
    set(PARERGON_DOTNET_PLATFORM_TARGET x64)
elseif(parergon_processor MATCHES "^(arm64|aarch64)$")
    set(parergon_architecture arm64)
    set(PARERGON_DOTNET_PLATFORM_TARGET ARM64)
elseif(parergon_processor MATCHES "^(win32|x86|i[3-6]86|amd64|x86_64|x64)$"
        AND CMAKE_SIZEOF_VOID_P EQUAL 4 AND WIN32)
    set(parergon_architecture x86)
    set(PARERGON_DOTNET_PLATFORM_TARGET x86)
else()
    message(FATAL_ERROR "Unsupported native architecture: ${parergon_processor}")
endif()

# The asset phase executes the built renderer, so its .NET process must use
# the same OS and architecture as the native libraries being compiled.
execute_process(
    COMMAND "${PARERGON_DOTNET_EXECUTABLE}" --info
    WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
    OUTPUT_VARIABLE parergon_dotnet_info
    ERROR_VARIABLE parergon_dotnet_info_error
)
string(REPLACE "\r\n" "\n" parergon_dotnet_info "${parergon_dotnet_info}")
if(NOT parergon_dotnet_info MATCHES "\n[ \t]+Architecture:[ \t]+([A-Za-z0-9_]+)")
    message(FATAL_ERROR "Cannot determine the selected dotnet host architecture.\n${parergon_dotnet_info_error}")
endif()
set(parergon_dotnet_architecture "${CMAKE_MATCH_1}")
if(NOT CMAKE_SYSTEM_NAME STREQUAL CMAKE_HOST_SYSTEM_NAME
        OR NOT parergon_dotnet_architecture STREQUAL parergon_architecture)
    message(FATAL_ERROR
        "Template preview generation requires native host builds and a matching .NET SDK architecture. "
        "Selected dotnet: ${parergon_dotnet_architecture}; native target: ${CMAKE_SYSTEM_NAME}/${parergon_architecture}. "
        "Install a matching SDK or select a matching native toolchain.")
endif()

if(CMAKE_SYSTEM_NAME STREQUAL "Windows")
    set(parergon_runtime_os win)
elseif(CMAKE_SYSTEM_NAME STREQUAL "Darwin")
    set(parergon_runtime_os osx)
elseif(CMAKE_SYSTEM_NAME STREQUAL "Linux")
    set(parergon_runtime_os linux)
else()
    message(FATAL_ERROR "Parergon supports Windows, Linux and macOS build hosts.")
endif()
set(PARERGON_RUNTIME_IDENTIFIER "${parergon_runtime_os}-${parergon_architecture}"
    CACHE STRING "Target .NET runtime identifier, matching the native toolchain")
set(parergon_runtime_pattern "^${parergon_runtime_os}-${parergon_architecture}$")
if(parergon_runtime_os STREQUAL "linux")
    set(parergon_runtime_pattern "^linux(-musl)?-${parergon_architecture}$")
endif()
if(NOT PARERGON_RUNTIME_IDENTIFIER MATCHES "${parergon_runtime_pattern}")
    message(FATAL_ERROR
        "PARERGON_RUNTIME_IDENTIFIER must match the native OS and architecture "
        "(${parergon_runtime_os}-${parergon_architecture}).")
endif()

set(parergon_configuration "$<LOWER_CASE:$<CONFIG>>")
set(PARERGON_DOTNET_ARTIFACTS_DIR "${CMAKE_BINARY_DIR}/dotnet")
set(PARERGON_DOTNET_PUBLISH_ARTIFACTS_DIR "${CMAKE_BINARY_DIR}/dotnet-publish")
set(PARERGON_MANAGED_OUTPUT_DIR
    "${PARERGON_DOTNET_ARTIFACTS_DIR}/bin/Parergon.App/${parergon_configuration}")
set(PARERGON_TEST_OUTPUT_DIR
    "${PARERGON_DOTNET_ARTIFACTS_DIR}/bin/Parergon.TemplateContractTests/${parergon_configuration}")
set(PARERGON_MANAGED_PUBLISH_OUTPUT_DIR
    "${CMAKE_BINARY_DIR}/managed-publish/${parergon_configuration}/${PARERGON_RUNTIME_IDENTIFIER}")
set(PARERGON_APP_OUTPUT_DIR "${PARERGON_OUTPUT_ROOT}/${parergon_configuration}")
set(PARERGON_PUBLISH_OUTPUT_DIR
    "${PARERGON_OUTPUT_ROOT}/publish/${parergon_configuration}/${PARERGON_RUNTIME_IDENTIFIER}")

# Peer modules own their compilation; only the product targets combine them.
add_subdirectory(app)
add_subdirectory(native)

set(PARERGON_PREVIEW_CONFIG "${CMAKE_BINARY_DIR}/preview-config/$<CONFIG>.cmake")
file(GENERATE OUTPUT "${PARERGON_PREVIEW_CONFIG}" CONTENT
"set(PARERGON_PREVIEW_REPOSITORY [==[${CMAKE_SOURCE_DIR}]==])
set(PARERGON_PREVIEW_TEMPLATES_DIR [==[${CMAKE_SOURCE_DIR}/templates]==])
set(PARERGON_PREVIEW_SOURCE [==[${PARERGON_TEMPLATE_PREVIEW_SOURCE}]==])
set(PARERGON_PREVIEW_SOURCE_MANIFEST [==[${PARERGON_TEMPLATE_PREVIEW_SOURCE_MANIFEST}]==])
set(PARERGON_PREVIEW_SOURCE_MAP [==[${PARERGON_TEMPLATE_PREVIEW_SOURCE_MAP}]==])
set(PARERGON_PREVIEW_EXIFTOOL [==[${PARERGON_TEMPLATE_PREVIEW_EXIFTOOL}]==])
set(PARERGON_PREVIEW_MANAGED_DIR [==[${PARERGON_MANAGED_OUTPUT_DIR}]==])
set(PARERGON_PREVIEW_RENDERER [==[$<TARGET_FILE:watermark_renderer>]==])
set(PARERGON_PREVIEW_TEXT_MEASUREMENT [==[$<TARGET_FILE:watermark_text_measurement>]==])
set(PARERGON_PREVIEW_DOTNET [==[${PARERGON_DOTNET_EXECUTABLE}]==])
set(PARERGON_PREVIEW_RUNTIME_IDENTIFIER [==[${PARERGON_RUNTIME_IDENTIFIER}]==])
set(PARERGON_PREVIEW_CACHE_ROOT [==[${CMAKE_BINARY_DIR}/generated/template-previews/${parergon_configuration}]==])
set(PARERGON_PREVIEW_RUNNER_ROOT [==[${CMAKE_BINARY_DIR}/preview-runner/${parergon_configuration}]==])
set(PARERGON_PREVIEW_SCRIPTS_DIR [==[${CMAKE_SOURCE_DIR}/cmake]==])
")
add_custom_target(parergon_template_previews
    COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${PARERGON_PREVIEW_CONFIG}"
        -P "${CMAKE_SOURCE_DIR}/cmake/GenerateTemplatePreviews.cmake"
    COMMENT "Checking generated template previews"
    USES_TERMINAL
    VERBATIM
)
add_dependencies(parergon_template_previews parergon_managed parergon_native)

get_filename_component(parergon_preview_asset_directory "${PARERGON_TEMPLATE_PREVIEW_SOURCE_MAP}" DIRECTORY)
add_custom_target(parergon_template_previews_regenerate
    COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${PARERGON_PREVIEW_CONFIG}"
        -DPARERGON_PREVIEW_FORCE=ON
        -P "${CMAKE_SOURCE_DIR}/cmake/GenerateTemplatePreviews.cmake"
    COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${PARERGON_PREVIEW_CONFIG}"
        -DPARERGON_PREVIEW_FORCE=ON
        "-DPARERGON_PREVIEW_DESTINATION=${parergon_preview_asset_directory}"
        -P "${CMAKE_SOURCE_DIR}/cmake/StageTemplatePreviews.cmake"
    COMMENT "Regenerating built-in template preview assets"
    USES_TERMINAL
    VERBATIM
)
add_dependencies(parergon_template_previews_regenerate parergon_managed parergon_native)

add_custom_target(parergon ALL
    COMMAND "${CMAKE_COMMAND}" -E make_directory "${PARERGON_APP_OUTPUT_DIR}"
    COMMAND "${CMAKE_COMMAND}" -E copy_directory
        "${PARERGON_MANAGED_OUTPUT_DIR}" "${PARERGON_APP_OUTPUT_DIR}"
    COMMAND "${CMAKE_COMMAND}" "-DPARERGON_TEMPLATE_OUTPUT=${PARERGON_APP_OUTPUT_DIR}"
        -P "${CMAKE_SOURCE_DIR}/cmake/RemoveRetiredTemplateDirectory.cmake"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different
        "$<TARGET_FILE:watermark_renderer>"
        "$<TARGET_FILE:watermark_text_measurement>"
        "${PARERGON_APP_OUTPUT_DIR}"
    COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${PARERGON_PREVIEW_CONFIG}"
        "-DPARERGON_PREVIEW_DESTINATION=${PARERGON_APP_OUTPUT_DIR}/assets/template-previews"
        -P "${CMAKE_SOURCE_DIR}/cmake/StageTemplatePreviews.cmake"
    COMMENT "Assembling Parergon in ${PARERGON_APP_OUTPUT_DIR}"
    VERBATIM
)
add_dependencies(parergon parergon_managed parergon_native parergon_template_previews)

add_custom_target(parergon_publish
    COMMAND "${CMAKE_COMMAND}" -E make_directory "${PARERGON_PUBLISH_OUTPUT_DIR}"
    COMMAND "${CMAKE_COMMAND}" -E copy_directory
        "${PARERGON_MANAGED_PUBLISH_OUTPUT_DIR}" "${PARERGON_PUBLISH_OUTPUT_DIR}"
    COMMAND "${CMAKE_COMMAND}" "-DPARERGON_TEMPLATE_OUTPUT=${PARERGON_PUBLISH_OUTPUT_DIR}"
        -P "${CMAKE_SOURCE_DIR}/cmake/RemoveRetiredTemplateDirectory.cmake"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different
        "$<TARGET_FILE:watermark_renderer>"
        "$<TARGET_FILE:watermark_text_measurement>"
        "${PARERGON_PUBLISH_OUTPUT_DIR}"
    COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${PARERGON_PREVIEW_CONFIG}"
        "-DPARERGON_PREVIEW_DESTINATION=${PARERGON_PUBLISH_OUTPUT_DIR}/assets/template-previews"
        -P "${CMAKE_SOURCE_DIR}/cmake/StageTemplatePreviews.cmake"
    COMMENT "Assembling published Parergon in ${PARERGON_PUBLISH_OUTPUT_DIR}"
    VERBATIM
)
add_dependencies(parergon_publish parergon_managed_publish parergon_native parergon_template_previews)

if(PARERGON_ENABLE_PACKAGING)
    include(cmake/Packaging.cmake)
endif()

if(BUILD_TESTING)
    add_custom_target(parergon_test_preparation
        COMMAND "${CMAKE_COMMAND}" -E copy_if_different
            "$<TARGET_FILE:watermark_renderer>"
            "$<TARGET_FILE:watermark_text_measurement>"
            "${PARERGON_TEST_OUTPUT_DIR}"
        COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${PARERGON_PREVIEW_CONFIG}"
            "-DPARERGON_PREVIEW_DESTINATION=${PARERGON_TEST_OUTPUT_DIR}/assets/template-previews"
            -P "${CMAKE_SOURCE_DIR}/cmake/StageTemplatePreviews.cmake"
        COMMENT "Preparing native libraries for managed tests"
        VERBATIM
    )
    add_dependencies(parergon_test_preparation
        parergon_tests_build parergon_native parergon_native_tests parergon_template_previews)
    add_test(NAME parergon_managed_contracts
        COMMAND "${PARERGON_DOTNET_EXECUTABLE}" test
            "${CMAKE_SOURCE_DIR}/tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj"
            --no-build --no-restore --configuration "$<CONFIG>"
            --artifacts-path "${PARERGON_DOTNET_ARTIFACTS_DIR}"
            "-p:PlatformTarget=${PARERGON_DOTNET_PLATFORM_TARGET}"
            --logger trx --results-directory "${CMAKE_BINARY_DIR}/test-results"
    )
    set_tests_properties(parergon_managed_contracts PROPERTIES
        WORKING_DIRECTORY "${CMAKE_SOURCE_DIR}"
    )
    add_test(NAME parergon_package_staging
        COMMAND "${CMAKE_COMMAND}"
            "-DPARERGON_TEST_SOURCE_DIR=${CMAKE_SOURCE_DIR}"
            "-DPARERGON_TEST_BINARY_DIR=${CMAKE_BINARY_DIR}/packaging-tests"
            -P "${CMAKE_SOURCE_DIR}/tests/packaging/PackageStagingTests.cmake"
    )
    add_custom_target(parergon_test
        COMMAND "${CMAKE_CTEST_COMMAND}" --test-dir "${CMAKE_BINARY_DIR}"
            --build-config "$<CONFIG>" --output-on-failure
        USES_TERMINAL
        VERBATIM
    )
    add_dependencies(parergon_test parergon_test_preparation)
endif()

message(STATUS "Parergon .NET SDK: ${parergon_dotnet_version}")
message(STATUS "Parergon runtime: ${PARERGON_RUNTIME_IDENTIFIER}")
message(STATUS "Parergon application output: ${PARERGON_OUTPUT_ROOT}/<configuration>")
