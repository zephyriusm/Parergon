cmake_minimum_required(VERSION 3.20)

project(watermark_core VERSION 0.1.0 LANGUAGES C CXX)

include(CTest)
include(ExternalProject)

# Every static dependency is linked into the two public ABI shared libraries.
# Set PIC before creating dependency targets, including their subdirectories.
set(CMAKE_POSITION_INDEPENDENT_CODE ON)

# Derive every repository-level location from this CMake file rather than the
# caller's working directory. This remains stable when the repository moves or
# CMake is invoked from a different shell location.
get_filename_component(
    WATERMARK_ROOT
    "${CMAKE_CURRENT_LIST_DIR}/../.."
    ABSOLUTE
)
set(WATERMARK_THIRD_PARTY_ROOT "${WATERMARK_ROOT}/third_party")

set(WATERMARK_DEPENDENCY_TRIPLET
    "${CMAKE_SYSTEM_NAME}-${CMAKE_SYSTEM_PROCESSOR}-${CMAKE_CXX_COMPILER_ID}")
string(TOLOWER "${WATERMARK_DEPENDENCY_TRIPLET}" WATERMARK_DEPENDENCY_TRIPLET)
string(REGEX REPLACE "[^a-z0-9._-]+" "-"
    WATERMARK_DEPENDENCY_TRIPLET
    "${WATERMARK_DEPENDENCY_TRIPLET}")
set(WATERMARK_THIRD_PARTY_BUILD_ROOT
    "${CMAKE_BINARY_DIR}/third_party/${WATERMARK_DEPENDENCY_TRIPLET}")

set(WATERMARK_NLOHMANN_JSON_SOURCE_DIR
    "${WATERMARK_THIRD_PARTY_ROOT}/json-3.12.0")
set(WATERMARK_ZLIB_SOURCE_DIR
    "${WATERMARK_THIRD_PARTY_ROOT}/zlib-1.3.2")
set(WATERMARK_LIBPNG_SOURCE_DIR
    "${WATERMARK_THIRD_PARTY_ROOT}/libpng-1.6.58")
set(WATERMARK_LIBJPEG_TURBO_SOURCE_DIR
    "${WATERMARK_THIRD_PARTY_ROOT}/libjpeg-turbo-3.2.0")
set(WATERMARK_LCMS2_SOURCE_DIR
    "${WATERMARK_THIRD_PARTY_ROOT}/lcms2-2.19.1")
set(WATERMARK_FREETYPE_SOURCE_DIR
    "${WATERMARK_THIRD_PARTY_ROOT}/freetype-2.13.3")
set(WATERMARK_HARFBUZZ_SOURCE_DIR
    "${WATERMARK_THIRD_PARTY_ROOT}/harfbuzz-14.3.1")
set(WATERMARK_LUNASVG_SOURCE_DIR
    "${WATERMARK_THIRD_PARTY_ROOT}/lunasvg-3.5.0")

function(watermark_require_directory label directory_path)
    if(NOT IS_DIRECTORY "${directory_path}")
        message(FATAL_ERROR
            "${label} source directory is missing: ${directory_path}\n"
            "Expected it below ${WATERMARK_THIRD_PARTY_ROOT}.")
    endif()
endfunction()

watermark_require_directory("nlohmann/json 3.12.0" "${WATERMARK_NLOHMANN_JSON_SOURCE_DIR}")
watermark_require_directory("zlib 1.3.2" "${WATERMARK_ZLIB_SOURCE_DIR}")
watermark_require_directory("libpng 1.6.58" "${WATERMARK_LIBPNG_SOURCE_DIR}")
watermark_require_directory("libjpeg-turbo 3.2.0" "${WATERMARK_LIBJPEG_TURBO_SOURCE_DIR}")
watermark_require_directory("Little CMS 2.19.1" "${WATERMARK_LCMS2_SOURCE_DIR}")
watermark_require_directory("FreeType 2.13.3" "${WATERMARK_FREETYPE_SOURCE_DIR}")
watermark_require_directory("HarfBuzz 14.3.1" "${WATERMARK_HARFBUZZ_SOURCE_DIR}")
watermark_require_directory("LunaSVG 3.5.0" "${WATERMARK_LUNASVG_SOURCE_DIR}")

message(STATUS "Watermark root: ${WATERMARK_ROOT}")
message(STATUS "Watermark third-party sources: ${WATERMARK_THIRD_PARTY_ROOT}")
message(STATUS "Watermark third-party build root: ${WATERMARK_THIRD_PARTY_BUILD_ROOT}")

# nlohmann/json is header-only. Its generated CMake files still stay under
# the active build tree rather than in the vendored source directory.
set(JSON_BuildTests OFF CACHE INTERNAL "")
set(JSON_Install OFF CACHE INTERNAL "")
add_subdirectory(
    "${WATERMARK_NLOHMANN_JSON_SOURCE_DIR}"
    "${WATERMARK_THIRD_PARTY_BUILD_ROOT}/json-3.12.0/build"
    EXCLUDE_FROM_ALL
)

# Build zlib as a local static target. libpng needs a ZLIB::ZLIB target, which
# is supplied by the project-local FindZLIB module immediately below.
set(ZLIB_BUILD_TESTING OFF CACHE BOOL "" FORCE)
set(ZLIB_BUILD_SHARED OFF CACHE BOOL "" FORCE)
set(ZLIB_BUILD_STATIC ON CACHE BOOL "" FORCE)
set(ZLIB_INSTALL OFF CACHE BOOL "" FORCE)
add_subdirectory(
    "${WATERMARK_ZLIB_SOURCE_DIR}"
    "${WATERMARK_THIRD_PARTY_BUILD_ROOT}/zlib-1.3.2/build"
    EXCLUDE_FROM_ALL
)
if(NOT TARGET zlibstatic)
    message(FATAL_ERROR "zlib 1.3.2 did not define its expected zlibstatic target.")
endif()

add_library(watermark_zlib INTERFACE)
target_link_libraries(watermark_zlib INTERFACE zlibstatic)
add_library(Watermark::Zlib ALIAS watermark_zlib)

# libpng's own CMake calls find_package(ZLIB). Restrict the local shim to this
# add_subdirectory call so it reliably uses the static zlib target above and
# never falls back to a machine-wide zlib installation.
set(_watermark_saved_module_path "${CMAKE_MODULE_PATH}")
list(PREPEND CMAKE_MODULE_PATH "${CMAKE_CURRENT_LIST_DIR}/cmake")
set(ZLIB_USE_STATIC_LIBS ON CACHE BOOL "" FORCE)
set(PNG_SHARED OFF CACHE BOOL "" FORCE)
set(PNG_STATIC ON CACHE BOOL "" FORCE)
set(PNG_TESTS OFF CACHE BOOL "" FORCE)
set(PNG_TOOLS OFF CACHE BOOL "" FORCE)
# This is an in-tree dependency. Suppressing its install/export rules avoids
# exporting png_static independently from the local zlibstatic target it uses.
set(SKIP_INSTALL_ALL ON CACHE BOOL "" FORCE)
add_subdirectory(
    "${WATERMARK_LIBPNG_SOURCE_DIR}"
    "${WATERMARK_THIRD_PARTY_BUILD_ROOT}/libpng-1.6.58/build"
    EXCLUDE_FROM_ALL
)
set(CMAKE_MODULE_PATH "${_watermark_saved_module_path}")
unset(_watermark_saved_module_path)
unset(SKIP_INSTALL_ALL CACHE)

if(NOT TARGET png_static)
    message(FATAL_ERROR "libpng 1.6.58 did not define its expected png_static target.")
endif()

add_library(watermark_libpng INTERFACE)
target_link_libraries(watermark_libpng INTERFACE png_static)
add_library(Watermark::Png ALIAS watermark_libpng)

# Little CMS provides the ICC v2/v4 parser and RGB color transforms used by
# the color-management foundation. Build only its static core library; tools,
# tests, shared binaries, and optional GPL plugins are intentionally excluded.
set(LCMS2_BUILD_SHARED OFF CACHE BOOL "" FORCE)
set(LCMS2_BUILD_STATIC ON CACHE BOOL "" FORCE)
set(LCMS2_BUILD_TOOLS OFF CACHE BOOL "" FORCE)
set(LCMS2_BUILD_TESTS OFF CACHE BOOL "" FORCE)
set(LCMS2_WITH_FASTFLOAT OFF CACHE BOOL "" FORCE)
set(LCMS2_WITH_THREADED_PLUGIN OFF CACHE BOOL "" FORCE)
add_subdirectory(
    "${WATERMARK_LCMS2_SOURCE_DIR}"
    "${WATERMARK_THIRD_PARTY_BUILD_ROOT}/lcms2-2.19.1/build"
    EXCLUDE_FROM_ALL
)
if(NOT TARGET lcms2)
    message(FATAL_ERROR "Little CMS 2.19.1 did not define its expected lcms2 target.")
endif()

add_library(watermark_lcms2 INTERFACE)
target_link_libraries(watermark_lcms2 INTERFACE lcms2)
add_library(Watermark::Lcms2 ALIAS watermark_lcms2)

# Text rasterization uses vendored FreeType and HarfBuzz only.  Disable every
# optional codec, platform-shaper, utility, and installation target so the
# build never falls back to a machine-wide font stack or adds unrelated tools.
set(FT_DISABLE_ZLIB ON CACHE BOOL "" FORCE)
set(FT_DISABLE_BZIP2 ON CACHE BOOL "" FORCE)
set(FT_DISABLE_PNG ON CACHE BOOL "" FORCE)
set(FT_DISABLE_HARFBUZZ ON CACHE BOOL "" FORCE)
set(FT_DISABLE_BROTLI ON CACHE BOOL "" FORCE)
set(FT_ENABLE_ERROR_STRINGS ON CACHE BOOL "" FORCE)
set(HB_HAVE_FREETYPE ON CACHE BOOL "" FORCE)
set(HB_HAVE_CAIRO OFF CACHE BOOL "" FORCE)
set(HB_HAVE_GRAPHITE2 OFF CACHE BOOL "" FORCE)
set(HB_HAVE_GLIB OFF CACHE BOOL "" FORCE)
set(HB_HAVE_ICU OFF CACHE BOOL "" FORCE)
set(HB_HAVE_GOBJECT OFF CACHE BOOL "" FORCE)
set(HB_HAVE_INTROSPECTION OFF CACHE BOOL "" FORCE)
set(HB_HAVE_UNISCRIBE OFF CACHE BOOL "" FORCE)
set(HB_HAVE_GDI OFF CACHE BOOL "" FORCE)
set(HB_HAVE_DIRECTWRITE OFF CACHE BOOL "" FORCE)
set(HB_BUILD_UTILS OFF CACHE BOOL "" FORCE)
set(HB_BUILD_SUBSET OFF CACHE BOOL "" FORCE)
set(HB_BUILD_RASTER OFF CACHE BOOL "" FORCE)
set(HB_BUILD_VECTOR OFF CACHE BOOL "" FORCE)
set(HB_BUILD_GPU OFF CACHE BOOL "" FORCE)
set(HB_BUILD_GPU_DEMO OFF CACHE STRING "" FORCE)

set(_watermark_saved_build_shared_libs "${BUILD_SHARED_LIBS}")
set(BUILD_SHARED_LIBS OFF)
set(SKIP_INSTALL_ALL ON CACHE BOOL "" FORCE)
add_subdirectory(
    "${WATERMARK_FREETYPE_SOURCE_DIR}"
    "${WATERMARK_THIRD_PARTY_BUILD_ROOT}/freetype-2.13.3/build"
    EXCLUDE_FROM_ALL
)
if(NOT TARGET freetype)
    message(FATAL_ERROR "FreeType 2.13.3 did not define its expected freetype target.")
endif()

add_subdirectory(
    "${WATERMARK_HARFBUZZ_SOURCE_DIR}"
    "${WATERMARK_THIRD_PARTY_BUILD_ROOT}/harfbuzz-14.3.1/build"
    EXCLUDE_FROM_ALL
)
set(BUILD_SHARED_LIBS "${_watermark_saved_build_shared_libs}")
unset(_watermark_saved_build_shared_libs)
unset(SKIP_INSTALL_ALL CACHE)
if(NOT TARGET harfbuzz)
    message(FATAL_ERROR "HarfBuzz 14.3.1 did not define its expected harfbuzz target.")
endif()

if(MSVC)
    # Both vendored text libraries contain UTF-8 source. Their upstream CMake
    # files do not add MSVC's source-encoding switch themselves.
    target_compile_options(freetype PRIVATE /utf-8)
    target_compile_options(harfbuzz PRIVATE /utf-8)
endif()

add_library(watermark_freetype INTERFACE)
target_link_libraries(watermark_freetype INTERFACE freetype)
add_library(Watermark::FreeType ALIAS watermark_freetype)

add_library(watermark_harfbuzz INTERFACE)
target_link_libraries(watermark_harfbuzz INTERFACE harfbuzz)
add_library(Watermark::HarfBuzz ALIAS watermark_harfbuzz)

# LunaSVG provides deterministic in-tree SVG Logo rasterization. Its bundled
# PlutoVG dependency is built statically; system fonts and example binaries
# are disabled so Logo rendering does not acquire environment-dependent state.
set(_watermark_saved_lunasvg_build_shared_libs "${BUILD_SHARED_LIBS}")
set(BUILD_SHARED_LIBS OFF)
set(LUNASVG_BUILD_EXAMPLES OFF CACHE BOOL "" FORCE)
set(LUNASVG_DISABLE_LOAD_SYSTEM_FONTS ON CACHE BOOL "" FORCE)
set(PLUTOVG_BUILD_EXAMPLES OFF CACHE BOOL "" FORCE)
add_subdirectory(
    "${WATERMARK_LUNASVG_SOURCE_DIR}"
    "${WATERMARK_THIRD_PARTY_BUILD_ROOT}/lunasvg-3.5.0/build"
    EXCLUDE_FROM_ALL
)
set(BUILD_SHARED_LIBS "${_watermark_saved_lunasvg_build_shared_libs}")
unset(_watermark_saved_lunasvg_build_shared_libs)
if(NOT TARGET lunasvg)
    message(FATAL_ERROR "LunaSVG 3.5.0 did not define its expected lunasvg target.")
endif()

add_library(watermark_lunasvg INTERFACE)
target_link_libraries(watermark_lunasvg INTERFACE lunasvg::lunasvg)
add_library(Watermark::LunaSvg ALIAS watermark_lunasvg)

# libjpeg-turbo intentionally uses a separate CMake invocation: its upstream
# project does not support add_subdirectory() integration. Its local source is
# never downloaded or modified; all generated files stay below the active build
# tree.
set(WATERMARK_LIBJPEG_TURBO_BUILD_ROOT
    "${WATERMARK_THIRD_PARTY_BUILD_ROOT}/libjpeg-turbo-3.2.0")
set(WATERMARK_LIBJPEG_TURBO_PREFIX
    "${WATERMARK_LIBJPEG_TURBO_BUILD_ROOT}/external")
set(WATERMARK_LIBJPEG_TURBO_BINARY_DIR
    "${WATERMARK_LIBJPEG_TURBO_BUILD_ROOT}/build")

# Match upstream's filename convention for MSVC and clang-cl. The archive
# directory below is explicitly configured rather than inferred from a generator.
if(MSVC OR CMAKE_C_SIMULATE_ID STREQUAL "MSVC")
    set(WATERMARK_LIBJPEG_TURBO_LIBRARY_FILE "jpeg-static.lib")
else()
    set(WATERMARK_LIBJPEG_TURBO_LIBRARY_FILE
        "${CMAKE_STATIC_LIBRARY_PREFIX}jpeg${CMAKE_STATIC_LIBRARY_SUFFIX}")
endif()
set(WATERMARK_LIBJPEG_TURBO_ARCHIVE_DIR
    "${WATERMARK_LIBJPEG_TURBO_BUILD_ROOT}/lib")

set(_watermark_libjpeg_cmake_args
    -DENABLE_SHARED:BOOL=OFF
    -DENABLE_STATIC:BOOL=ON
    -DWITH_TURBOJPEG:BOOL=OFF
    -DWITH_TOOLS:BOOL=OFF
    -DWITH_TESTS:BOOL=OFF
    -DWITH_SIMD:BOOL=OFF
    -DWITH_CRT_DLL:BOOL=ON
    -DCMAKE_POSITION_INDEPENDENT_CODE:BOOL=ON
    "-DCMAKE_ARCHIVE_OUTPUT_DIRECTORY:PATH=${WATERMARK_LIBJPEG_TURBO_ARCHIVE_DIR}"
)
set(_watermark_libjpeg_forwarded_variables
    CMAKE_C_COMPILER
    CMAKE_C_COMPILER_ARG1
    CMAKE_C_COMPILER_TARGET
    CMAKE_C_COMPILER_EXTERNAL_TOOLCHAIN
    CMAKE_C_COMPILER_LAUNCHER
    CMAKE_C_FLAGS
    CMAKE_MAKE_PROGRAM
    CMAKE_TOOLCHAIN_FILE
    CMAKE_SYSROOT
    CMAKE_SYSROOT_COMPILE
    CMAKE_SYSROOT_LINK
    CMAKE_OSX_ARCHITECTURES
    CMAKE_OSX_SYSROOT
    CMAKE_OSX_DEPLOYMENT_TARGET
)
if(CMAKE_CROSSCOMPILING)
    list(APPEND _watermark_libjpeg_forwarded_variables
        CMAKE_SYSTEM_NAME CMAKE_SYSTEM_PROCESSOR)
endif()

if(CMAKE_CONFIGURATION_TYPES)
    string(REPLACE ";" "|" _watermark_libjpeg_configurations
        "${CMAKE_CONFIGURATION_TYPES}")
    list(APPEND _watermark_libjpeg_cmake_args
        "-DCMAKE_CONFIGURATION_TYPES:STRING=${_watermark_libjpeg_configurations}")
    foreach(_watermark_configuration IN LISTS CMAKE_CONFIGURATION_TYPES)
        string(TOUPPER "${_watermark_configuration}" _watermark_configuration_upper)
        list(APPEND _watermark_libjpeg_cmake_args
            "-DCMAKE_ARCHIVE_OUTPUT_DIRECTORY_${_watermark_configuration_upper}:PATH=${WATERMARK_LIBJPEG_TURBO_ARCHIVE_DIR}/${_watermark_configuration}")
        list(APPEND _watermark_libjpeg_forwarded_variables
            "CMAKE_C_FLAGS_${_watermark_configuration_upper}")
    endforeach()
    set(WATERMARK_LIBJPEG_TURBO_LIBRARY_PATH
        "${WATERMARK_LIBJPEG_TURBO_ARCHIVE_DIR}/$<CONFIG>/${WATERMARK_LIBJPEG_TURBO_LIBRARY_FILE}")
else()
    list(APPEND _watermark_libjpeg_cmake_args
        "-DCMAKE_BUILD_TYPE:STRING=${CMAKE_BUILD_TYPE}")
    string(TOUPPER "${CMAKE_BUILD_TYPE}" _watermark_configuration_upper)
    list(APPEND _watermark_libjpeg_forwarded_variables
        "CMAKE_C_FLAGS_${_watermark_configuration_upper}")
    set(WATERMARK_LIBJPEG_TURBO_LIBRARY_PATH
        "${WATERMARK_LIBJPEG_TURBO_ARCHIVE_DIR}/${WATERMARK_LIBJPEG_TURBO_LIBRARY_FILE}")
endif()

# ExternalProject inherits the parent's generator, platform, and toolset.
# Forward the selected compiler and platform settings as well, so its separate
# configure step cannot silently use a different compiler or build type.
foreach(_watermark_variable IN LISTS _watermark_libjpeg_forwarded_variables)
    if(DEFINED ${_watermark_variable} AND NOT "${${_watermark_variable}}" STREQUAL "")
        set(_watermark_value "${${_watermark_variable}}")
        if(_watermark_variable STREQUAL "CMAKE_TOOLCHAIN_FILE"
            AND NOT IS_ABSOLUTE "${_watermark_value}")
            if(EXISTS "${CMAKE_BINARY_DIR}/${_watermark_value}")
                get_filename_component(_watermark_value "${_watermark_value}"
                    ABSOLUTE BASE_DIR "${CMAKE_BINARY_DIR}")
            else()
                get_filename_component(_watermark_value "${_watermark_value}"
                    ABSOLUTE BASE_DIR "${CMAKE_SOURCE_DIR}")
            endif()
        endif()
        string(REPLACE ";" "|" _watermark_value "${_watermark_value}")
        list(APPEND _watermark_libjpeg_cmake_args
            "-D${_watermark_variable}:STRING=${_watermark_value}")
    endif()
endforeach()

ExternalProject_Add(libjpeg_turbo_external
    PREFIX "${WATERMARK_LIBJPEG_TURBO_PREFIX}"
    SOURCE_DIR "${WATERMARK_LIBJPEG_TURBO_SOURCE_DIR}"
    BINARY_DIR "${WATERMARK_LIBJPEG_TURBO_BINARY_DIR}"
    DOWNLOAD_COMMAND ""
    UPDATE_COMMAND ""
    UPDATE_DISCONNECTED TRUE
    LIST_SEPARATOR "|"
    CMAKE_ARGS ${_watermark_libjpeg_cmake_args}
    BUILD_COMMAND
        ${CMAKE_COMMAND} --build <BINARY_DIR> --config $<CONFIG> --target jpeg-static
    # Delegate source-change detection to the inner build's dependency graph.
    BUILD_ALWAYS TRUE
    INSTALL_COMMAND ""
    BUILD_BYPRODUCTS "${WATERMARK_LIBJPEG_TURBO_LIBRARY_PATH}"
)

add_library(watermark_libjpeg_turbo STATIC IMPORTED GLOBAL)
if(CMAKE_CONFIGURATION_TYPES)
    foreach(_watermark_configuration IN LISTS CMAKE_CONFIGURATION_TYPES)
        string(TOUPPER "${_watermark_configuration}" _watermark_configuration_upper)
        set_property(TARGET watermark_libjpeg_turbo APPEND PROPERTY
            IMPORTED_CONFIGURATIONS "${_watermark_configuration_upper}")
        set_target_properties(watermark_libjpeg_turbo PROPERTIES
            "IMPORTED_LOCATION_${_watermark_configuration_upper}"
                "${WATERMARK_LIBJPEG_TURBO_ARCHIVE_DIR}/${_watermark_configuration}/${WATERMARK_LIBJPEG_TURBO_LIBRARY_FILE}")
    endforeach()
else()
    set_target_properties(watermark_libjpeg_turbo PROPERTIES
        IMPORTED_LOCATION "${WATERMARK_LIBJPEG_TURBO_LIBRARY_PATH}"
    )
endif()
unset(_watermark_libjpeg_cmake_args)
unset(_watermark_libjpeg_forwarded_variables)
unset(_watermark_libjpeg_configurations)
unset(_watermark_configuration)
unset(_watermark_configuration_upper)
unset(_watermark_variable)
unset(_watermark_value)
add_dependencies(watermark_libjpeg_turbo libjpeg_turbo_external)
add_library(Watermark::LibJpegTurbo ALIAS watermark_libjpeg_turbo)

add_library(watermark_core STATIC
    src/auto_foreground.cpp
    src/color_compositor.cpp
    src/source_curve_transform.cpp
    src/color_management.cpp
    src/decoded_image.cpp
    src/diagnostics.cpp
    src/jpeg_decode_bridge.c
    src/jpeg_decoder.cpp
    src/jpeg_encode_bridge.c
    src/jpeg_encoder.cpp
    src/layered_frame_renderer.cpp
    src/info_bar_text_renderer.cpp
    src/info_bar_logo_renderer.cpp
    src/native_render_request.cpp
    src/pixel_buffer.cpp
    src/png_decode_bridge.c
    src/png_decoder.cpp
    src/png_encode_bridge.c
    src/png_encoder.cpp
    src/raster_frame_renderer.cpp
    src/watermark_core.cpp
)
add_library(Watermark::Core ALIAS watermark_core)

target_compile_features(watermark_core PUBLIC cxx_std_20)
target_include_directories(watermark_core
    PUBLIC
        $<BUILD_INTERFACE:${CMAKE_CURRENT_SOURCE_DIR}/include>
    PRIVATE
        "${WATERMARK_LIBJPEG_TURBO_SOURCE_DIR}/src"
        "${WATERMARK_LIBJPEG_TURBO_BINARY_DIR}"
)

set_target_properties(watermark_core PROPERTIES
    C_STANDARD 11
    C_STANDARD_REQUIRED ON
    CXX_EXTENSIONS OFF
    POSITION_INDEPENDENT_CODE ON
)

if(MSVC)
    target_compile_options(watermark_core PRIVATE /W4 /permissive- /utf-8 /Zc:__cplusplus)
else()
    target_compile_options(watermark_core PRIVATE -Wall -Wextra -Wpedantic)
endif()

find_package(Threads REQUIRED)

target_link_libraries(watermark_core
    PRIVATE
        Threads::Threads
        nlohmann_json::nlohmann_json
        Watermark::LibJpegTurbo
        Watermark::Lcms2
        Watermark::Png
        Watermark::FreeType
        Watermark::HarfBuzz
        Watermark::LunaSvg
)

# Managed Grid resolution needs exact text dimensions, but it must not
# duplicate shaping logic in .NET. This compact shared library exposes only a
# FreeType + HarfBuzz measurement API; it has no template, Grid, or raster
# layout responsibilities.
add_library(watermark_text_measurement SHARED
    src/text_measurement_api.cpp
)
target_compile_features(watermark_text_measurement PRIVATE cxx_std_20)
target_compile_definitions(watermark_text_measurement PRIVATE WATERMARK_TEXT_MEASUREMENT_BUILD)
target_include_directories(watermark_text_measurement
    PUBLIC
        $<BUILD_INTERFACE:${CMAKE_CURRENT_SOURCE_DIR}/include>
)
target_link_libraries(watermark_text_measurement PRIVATE watermark_core nlohmann_json::nlohmann_json)
set_target_properties(watermark_text_measurement PROPERTIES
    OUTPUT_NAME "watermark_text_measurement"
    CXX_EXTENSIONS OFF
)
if(MSVC)
    target_compile_options(watermark_text_measurement PRIVATE /W4 /permissive- /utf-8 /Zc:__cplusplus)
else()
    target_compile_options(watermark_text_measurement PRIVATE -Wall -Wextra -Wpedantic)
endif()

# Keep every locally provided third-party library part of a normal core build.
add_custom_target(watermark_third_party_dependencies)
add_dependencies(
    watermark_third_party_dependencies
    zlibstatic
    png_static
    libjpeg_turbo_external
    lcms2
    freetype
    harfbuzz
    lunasvg
)
add_dependencies(watermark_core watermark_third_party_dependencies)
add_dependencies(watermark_text_measurement watermark_third_party_dependencies)

# The renderer ABI remains separate from the internal C++ core. It owns the
# PreviewFrame and PreviewProxy C ABI while sharing the existing render core.
add_library(watermark_renderer SHARED
    src/preview_frame_api.cpp
    src/renderer_diagnostics_api.cpp
    src/thumbnail_api.cpp
    src/logo_measurement_api.cpp
)
target_compile_features(watermark_renderer PRIVATE cxx_std_20)
target_compile_definitions(watermark_renderer PRIVATE WATERMARK_RENDERER_BUILD)
target_include_directories(watermark_renderer
    PUBLIC
        $<BUILD_INTERFACE:${CMAKE_CURRENT_SOURCE_DIR}/include>
)
target_link_libraries(watermark_renderer PRIVATE watermark_core)
set_target_properties(watermark_renderer PROPERTIES
    OUTPUT_NAME "watermark_renderer"
    CXX_EXTENSIONS OFF
)
if(MSVC)
    target_compile_options(watermark_renderer PRIVATE /W4 /permissive- /utf-8 /Zc:__cplusplus)
else()
    target_compile_options(watermark_renderer PRIVATE -Wall -Wextra -Wpedantic)
endif()
add_dependencies(watermark_renderer watermark_third_party_dependencies)

if(BUILD_TESTING)
    add_executable(watermark_core_joining_thread_tests tests/joining_thread_tests.cpp)
    target_include_directories(watermark_core_joining_thread_tests
        PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src"
    )
    target_compile_features(watermark_core_joining_thread_tests PRIVATE cxx_std_20)
    target_link_libraries(watermark_core_joining_thread_tests PRIVATE Threads::Threads)
    add_test(NAME watermark_core_joining_thread_tests COMMAND watermark_core_joining_thread_tests)
    set_tests_properties(watermark_core_joining_thread_tests PROPERTIES TIMEOUT 30)

    add_executable(watermark_core_auto_foreground_tests tests/auto_foreground_tests.cpp)
    target_link_libraries(watermark_core_auto_foreground_tests PRIVATE watermark_core)
    add_test(NAME watermark_core_auto_foreground_tests COMMAND watermark_core_auto_foreground_tests
        "${CMAKE_CURRENT_SOURCE_DIR}/../../tests/Parergon.TemplateContractTests/Fixtures/raster-logos/sony_alpha.png"
        "${CMAKE_CURRENT_SOURCE_DIR}/../../tests/Parergon.TemplateContractTests/Fixtures/raster-logos/xiaomi.png")
    add_executable(watermark_renderer_preview_frame_api_tests
        tests/preview_frame_api_tests.cpp
    )
    target_link_libraries(
        watermark_renderer_preview_frame_api_tests
        PRIVATE
            watermark_renderer
    )
    target_compile_features(watermark_renderer_preview_frame_api_tests PRIVATE cxx_std_20)
    add_test(
        NAME watermark_renderer_preview_frame_api_tests
        COMMAND watermark_renderer_preview_frame_api_tests
    )

    add_executable(watermark_renderer_diagnostics_api_tests
        tests/diagnostics_api_tests.cpp
    )
    target_link_libraries(
        watermark_renderer_diagnostics_api_tests
        PRIVATE
            watermark_core
            watermark_renderer
            watermark_text_measurement
    )
    target_compile_features(watermark_renderer_diagnostics_api_tests PRIVATE cxx_std_20)
    if(MSVC)
        target_compile_options(
            watermark_renderer_diagnostics_api_tests
            PRIVATE
                /W4
                /permissive-
                /utf-8
                /Zc:__cplusplus
        )
    else()
        target_compile_options(
            watermark_renderer_diagnostics_api_tests
            PRIVATE
                -Wall
                -Wextra
                -Wpedantic
        )
    endif()
    add_test(
        NAME watermark_renderer_diagnostics_api_tests
        COMMAND watermark_renderer_diagnostics_api_tests
    )

    add_executable(watermark_renderer_thumbnail_api_tests
        tests/thumbnail_api_tests.cpp
    )
    target_link_libraries(
        watermark_renderer_thumbnail_api_tests
        PRIVATE
            watermark_renderer
    )
    target_compile_features(watermark_renderer_thumbnail_api_tests PRIVATE cxx_std_20)
    add_test(
        NAME watermark_renderer_thumbnail_api_tests
        COMMAND watermark_renderer_thumbnail_api_tests
    )

    add_executable(watermark_renderer_preview_image_operations_tests
        tests/preview_image_operations_tests.cpp
    )
    target_link_libraries(watermark_renderer_preview_image_operations_tests PRIVATE watermark_core)
    target_include_directories(watermark_renderer_preview_image_operations_tests
        PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src"
    )
    target_compile_features(watermark_renderer_preview_image_operations_tests PRIVATE cxx_std_20)
    add_test(
        NAME watermark_renderer_preview_image_operations_tests
        COMMAND watermark_renderer_preview_image_operations_tests
    )

    add_executable(watermark_core_contract_tests
        tests/render_contract_tests.cpp
    )
    target_link_libraries(watermark_core_contract_tests PRIVATE watermark_core)

    add_test(NAME watermark_core_contract_tests COMMAND watermark_core_contract_tests)

    add_executable(watermark_core_native_render_request_tests
        tests/native_render_request_tests.cpp
    )
    target_link_libraries(watermark_core_native_render_request_tests PRIVATE watermark_core)

    add_test(
        NAME watermark_core_native_render_request_tests
        COMMAND watermark_core_native_render_request_tests
    )

    set(INFO_BAR_TEXT_RENDERER_TEST_ROBOTO_FONT
        "${WATERMARK_ROOT}/assets/fonts/Montserrat-VariableFont_wght.ttf")
    set(INFO_BAR_TEXT_RENDERER_TEST_SOURCE_HAN_FONT
        "${WATERMARK_ROOT}/assets/fonts/SourceHanSans-VF.otf.ttc")
    set(INFO_BAR_TEXT_RENDERER_TEST_SCRIPT_FONT
        "${WATERMARK_ROOT}/assets/fonts/Italianno-Regular.ttf")
    if(EXISTS "${INFO_BAR_TEXT_RENDERER_TEST_ROBOTO_FONT}")
        add_executable(watermark_core_text_measurement_api_tests
            tests/text_measurement_api_tests.cpp
        )
        target_link_libraries(
            watermark_core_text_measurement_api_tests
            PRIVATE
                watermark_text_measurement
        )
        target_compile_features(watermark_core_text_measurement_api_tests PRIVATE cxx_std_20)
        add_test(
            NAME watermark_core_text_measurement_api_tests
            COMMAND watermark_core_text_measurement_api_tests
                "${INFO_BAR_TEXT_RENDERER_TEST_ROBOTO_FONT}"
        )

        add_executable(watermark_core_connector_rasterization_tests
            tests/connector_rasterization_tests.cpp
        )
        target_link_libraries(
            watermark_core_connector_rasterization_tests
            PRIVATE
                watermark_core
        )
        if(MSVC)
            target_compile_options(
                watermark_core_connector_rasterization_tests
                PRIVATE
                    /utf-8
            )
        endif()
        add_test(
            NAME watermark_core_connector_rasterization_tests
            COMMAND watermark_core_connector_rasterization_tests
                "${INFO_BAR_TEXT_RENDERER_TEST_ROBOTO_FONT}"
        )
    else()
        message(STATUS "Skipping text measurement API test because its Latin font fixture is unavailable.")
    endif()
    if(EXISTS "${INFO_BAR_TEXT_RENDERER_TEST_ROBOTO_FONT}"
        AND EXISTS "${INFO_BAR_TEXT_RENDERER_TEST_SOURCE_HAN_FONT}"
        AND EXISTS "${INFO_BAR_TEXT_RENDERER_TEST_SCRIPT_FONT}")
        add_executable(watermark_core_font_fallback_tests tests/font_fallback_tests.cpp)
        target_link_libraries(watermark_core_font_fallback_tests PRIVATE
            watermark_core watermark_text_measurement nlohmann_json::nlohmann_json)
        target_compile_features(watermark_core_font_fallback_tests PRIVATE cxx_std_20)
        add_test(NAME watermark_core_font_fallback_tests COMMAND watermark_core_font_fallback_tests
            "${INFO_BAR_TEXT_RENDERER_TEST_ROBOTO_FONT}"
            "${INFO_BAR_TEXT_RENDERER_TEST_SOURCE_HAN_FONT}"
            "${INFO_BAR_TEXT_RENDERER_TEST_SCRIPT_FONT}")
        add_executable(watermark_core_info_bar_text_renderer_tests
            tests/info_bar_text_renderer_tests.cpp
        )
        target_include_directories(
            watermark_core_info_bar_text_renderer_tests
            PRIVATE
                "${WATERMARK_LCMS2_SOURCE_DIR}/include"
        )
        target_link_libraries(
            watermark_core_info_bar_text_renderer_tests
            PRIVATE
                watermark_core
                Watermark::Lcms2
        )
        if(MSVC)
            target_compile_options(
                watermark_core_info_bar_text_renderer_tests
                PRIVATE
                    /utf-8
                    /wd5033
            )
        endif()
        add_test(
            NAME watermark_core_info_bar_text_renderer_tests
            COMMAND watermark_core_info_bar_text_renderer_tests
                "${INFO_BAR_TEXT_RENDERER_TEST_ROBOTO_FONT}"
                "${INFO_BAR_TEXT_RENDERER_TEST_SOURCE_HAN_FONT}"
                "${INFO_BAR_TEXT_RENDERER_TEST_SCRIPT_FONT}"
        )
    else()
        message(STATUS "Skipping InfoBar text renderer test because its project font fixtures are unavailable.")
    endif()

    add_executable(watermark_core_image_core_tests
        tests/image_core_tests.cpp
    )
    target_link_libraries(watermark_core_image_core_tests PRIVATE watermark_core)

    add_test(NAME watermark_core_image_core_tests COMMAND watermark_core_image_core_tests)

    add_executable(watermark_core_color_management_tests
        tests/color_management_tests.cpp
    )
    target_link_libraries(
        watermark_core_color_management_tests
        PRIVATE
            watermark_core
    )
    add_test(
        NAME watermark_core_color_management_tests
        COMMAND watermark_core_color_management_tests
            "${WATERMARK_LCMS2_SOURCE_DIR}/testbed/test4.icc"
    )

    add_executable(watermark_core_source_curve_transform_tests
        tests/source_curve_transform_tests.cpp
    )
    target_include_directories(watermark_core_source_curve_transform_tests
        PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src"
    )
    target_link_libraries(watermark_core_source_curve_transform_tests
        PRIVATE watermark_core Watermark::Lcms2
    )
    target_compile_features(watermark_core_source_curve_transform_tests PRIVATE cxx_std_20)
    add_test(
        NAME watermark_core_source_curve_transform_tests
        COMMAND watermark_core_source_curve_transform_tests
            "${WATERMARK_LCMS2_SOURCE_DIR}/testbed/test4.icc"
    )

    set(COLOR_COMPOSITOR_TEST_LOGO
        "${WATERMARK_ROOT}/tests/Parergon.TemplateContractTests/Fixtures/raster-logos/olympus_blue_gold.png")
    if(EXISTS "${COLOR_COMPOSITOR_TEST_LOGO}")
        add_executable(watermark_core_color_compositor_tests
            tests/color_compositor_tests.cpp
        )
        target_link_libraries(
            watermark_core_color_compositor_tests
            PRIVATE
                watermark_core
                Watermark::Lcms2
        )
        add_test(
            NAME watermark_core_color_compositor_tests
            COMMAND watermark_core_color_compositor_tests
                "${WATERMARK_LCMS2_SOURCE_DIR}/testbed/test4.icc"
                "${COLOR_COMPOSITOR_TEST_LOGO}"
        )
    else()
        message(STATUS "Skipping color compositor logo test because its project Logo fixture is unavailable.")
    endif()

    add_executable(watermark_core_color_compositor_visual_review
        tests/color_compositor_visual_review.cpp
    )
    target_link_libraries(
        watermark_core_color_compositor_visual_review
        PRIVATE
            watermark_core
    )

    add_executable(watermark_core_jpeg_encoder_tests
        tests/jpeg_encoder_tests.cpp
    )
    target_link_libraries(watermark_core_jpeg_encoder_tests PRIVATE watermark_core)

    add_test(NAME watermark_core_jpeg_encoder_tests COMMAND watermark_core_jpeg_encoder_tests)

    add_executable(watermark_core_png_encoder_tests
        tests/png_encoder_tests.cpp
    )
    target_link_libraries(watermark_core_png_encoder_tests PRIVATE watermark_core)

    add_test(NAME watermark_core_png_encoder_tests COMMAND watermark_core_png_encoder_tests)

    add_executable(watermark_core_raster_frame_renderer_tests
        tests/raster_frame_renderer_tests.cpp
    )
    target_link_libraries(
        watermark_core_raster_frame_renderer_tests
        PRIVATE
            watermark_core
    )
    add_test(
        NAME watermark_core_raster_frame_renderer_tests
        COMMAND watermark_core_raster_frame_renderer_tests
            "${WATERMARK_LCMS2_SOURCE_DIR}/testbed/test4.icc"
    )

    add_executable(watermark_core_layered_frame_renderer_tests
        tests/layered_frame_renderer_tests.cpp
    )
    target_link_libraries(watermark_core_layered_frame_renderer_tests PRIVATE watermark_core)
    add_test(
        NAME watermark_core_layered_frame_renderer_tests
        COMMAND watermark_core_layered_frame_renderer_tests
            "${WATERMARK_LCMS2_SOURCE_DIR}/testbed/test4.icc"
            "${WATERMARK_ROOT}/assets/fonts/Oxanium-Regular.ttf"
    )

    set(LOGO_RASTERIZATION_TEST_PNG
        "${WATERMARK_ROOT}/tests/Parergon.TemplateContractTests/Fixtures/raster-logos/nikon.png")
    set(LOGO_RASTERIZATION_TEST_SVG
        "${WATERMARK_ROOT}/tests/Parergon.TemplateContractTests/Fixtures/logo-registry.svg")
    if(EXISTS "${LOGO_RASTERIZATION_TEST_PNG}"
        AND EXISTS "${LOGO_RASTERIZATION_TEST_SVG}")
        add_executable(watermark_core_logo_rasterization_tests
            tests/logo_rasterization_tests.cpp
        )
        target_link_libraries(
            watermark_core_logo_rasterization_tests
            PRIVATE
                watermark_core
        )
        add_test(
            NAME watermark_core_logo_rasterization_tests
            COMMAND watermark_core_logo_rasterization_tests
                "${LOGO_RASTERIZATION_TEST_PNG}"
                "${LOGO_RASTERIZATION_TEST_SVG}"
        )
    else()
        message(STATUS "Skipping Logo rasterization test because PNG or SVG Logo fixtures are unavailable.")
    endif()

    add_executable(watermark_core_raster_frame_renderer_visual_review
        tests/raster_frame_renderer_visual_review.cpp
    )
    target_link_libraries(
        watermark_core_raster_frame_renderer_visual_review
        PRIVATE
            watermark_core
    )

    add_executable(watermark_core_native_text_rasterization_visual_review
        tests/native_text_rasterization_visual_review.cpp
    )
    target_link_libraries(
        watermark_core_native_text_rasterization_visual_review
        PRIVATE
            watermark_core
    )
    if(WIN32)
        target_link_libraries(
            watermark_core_native_text_rasterization_visual_review
            PRIVATE
                Psapi
        )
    endif()

    add_executable(watermark_core_third_party_integration_tests
        tests/third_party_integration_tests.cpp
    )
    target_link_libraries(watermark_core_third_party_integration_tests
        PRIVATE
            nlohmann_json::nlohmann_json
            Watermark::Lcms2
            Watermark::Zlib
            Watermark::Png
    )
    add_test(
        NAME watermark_core_third_party_integration_tests
        COMMAND watermark_core_third_party_integration_tests
    )

    set(JPEG_DECODER_TEST_FIXTURE
        "${CMAKE_CURRENT_SOURCE_DIR}/../../tests/TestsPhotos/DSC_0411-3.jpg")
    set(JPEG_DECODER_TEST_NON_JPEG_FIXTURE
        "${CMAKE_CURRENT_SOURCE_DIR}/../../tests/TestsPhotos/_DSC9219.png")
    if(EXISTS "${JPEG_DECODER_TEST_FIXTURE}"
        AND EXISTS "${JPEG_DECODER_TEST_NON_JPEG_FIXTURE}")
        add_executable(watermark_core_jpeg_decoder_tests
            tests/jpeg_decoder_tests.cpp
        )
        target_link_libraries(watermark_core_jpeg_decoder_tests PRIVATE watermark_core)

        add_test(
            NAME watermark_core_jpeg_decoder_tests
            COMMAND watermark_core_jpeg_decoder_tests
                "${JPEG_DECODER_TEST_FIXTURE}"
                "${JPEG_DECODER_TEST_NON_JPEG_FIXTURE}"
        )
    else()
        message(STATUS "Skipping JPEG decoder test because its project fixtures are unavailable.")
    endif()

    set(PNG_DECODER_TEST_RGB16_FIXTURE
        "${CMAKE_CURRENT_SOURCE_DIR}/../../tests/TestsPhotos/_DSC9219-2.png")
    set(PNG_DECODER_TEST_STANDARD_RGB16_FIXTURE
        "${CMAKE_CURRENT_SOURCE_DIR}/../../tests/TestsPhotos/_DSC9219.png")
    set(PNG_DECODER_TEST_NON_PNG_FIXTURE
        "${CMAKE_CURRENT_SOURCE_DIR}/../../tests/TestsPhotos/DSC_0411-3.jpg")
    set(PNG_DECODER_TEST_PALETTE_FIXTURE
        "${WATERMARK_LIBPNG_SOURCE_DIR}/contrib/testpngs/palette-8-tRNS.png")
    set(PNG_DECODER_TEST_GRAY_ALPHA_FIXTURE
        "${WATERMARK_LIBPNG_SOURCE_DIR}/contrib/testpngs/gray-alpha-16.png")
    set(PNG_DECODER_TEST_INTERLACED_FIXTURE
        "${WATERMARK_LIBPNG_SOURCE_DIR}/contrib/pngsuite/ibasn6a16.png")
    set(PNG_DECODER_TEST_SRGB_FIXTURE
        "${WATERMARK_LIBPNG_SOURCE_DIR}/contrib/testpngs/rgb-8-sRGB.png")
    set(PNG_DECODER_TEST_GAMMA_CHROMATICITIES_FIXTURE
        "${WATERMARK_LIBPNG_SOURCE_DIR}/contrib/testpngs/rgb-8-1.8.png")
    if(EXISTS "${PNG_DECODER_TEST_RGB16_FIXTURE}"
        AND EXISTS "${PNG_DECODER_TEST_STANDARD_RGB16_FIXTURE}"
        AND EXISTS "${PNG_DECODER_TEST_NON_PNG_FIXTURE}"
        AND EXISTS "${PNG_DECODER_TEST_PALETTE_FIXTURE}"
        AND EXISTS "${PNG_DECODER_TEST_GRAY_ALPHA_FIXTURE}"
        AND EXISTS "${PNG_DECODER_TEST_INTERLACED_FIXTURE}"
        AND EXISTS "${PNG_DECODER_TEST_SRGB_FIXTURE}"
        AND EXISTS "${PNG_DECODER_TEST_GAMMA_CHROMATICITIES_FIXTURE}")
        add_executable(watermark_core_png_decoder_tests
            tests/png_decoder_tests.cpp
        )
        target_link_libraries(watermark_core_png_decoder_tests PRIVATE watermark_core)

        add_test(
            NAME watermark_core_png_decoder_tests
            COMMAND watermark_core_png_decoder_tests
                "${PNG_DECODER_TEST_RGB16_FIXTURE}"
                "${PNG_DECODER_TEST_STANDARD_RGB16_FIXTURE}"
                "${PNG_DECODER_TEST_NON_PNG_FIXTURE}"
                "${PNG_DECODER_TEST_PALETTE_FIXTURE}"
                "${PNG_DECODER_TEST_GRAY_ALPHA_FIXTURE}"
                "${PNG_DECODER_TEST_INTERLACED_FIXTURE}"
                "${PNG_DECODER_TEST_SRGB_FIXTURE}"
                "${PNG_DECODER_TEST_GAMMA_CHROMATICITIES_FIXTURE}"
        )
    else()
        message(STATUS "Skipping PNG decoder test because one or more fixtures are unavailable.")
    endif()

    option(
        WATERMARK_ENABLE_LARGE_PNG_DECODER_TEST
        "Enable the large project PNG decoder stress test."
        OFF
    )
    set(PNG_DECODER_TEST_LARGE_RGB16_FIXTURE
        "${CMAKE_CURRENT_SOURCE_DIR}/../../tests/TestsPhotos/_DSC8013-编辑.png")
    if(WATERMARK_ENABLE_LARGE_PNG_DECODER_TEST
        AND EXISTS "${PNG_DECODER_TEST_LARGE_RGB16_FIXTURE}")
        add_executable(watermark_core_png_large_decoder_test
            tests/png_large_decoder_test.cpp
        )
        target_link_libraries(watermark_core_png_large_decoder_test PRIVATE watermark_core)

        add_test(
            NAME watermark_core_png_large_decoder_test
            COMMAND watermark_core_png_large_decoder_test
                "${PNG_DECODER_TEST_LARGE_RGB16_FIXTURE}"
        )
        set_tests_properties(
            watermark_core_png_large_decoder_test
            PROPERTIES RUN_SERIAL TRUE
        )
    endif()
endif()
