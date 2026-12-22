cmake_minimum_required(VERSION 3.25)

# Exercise staging in independent processes, as the real packaging targets do.
if(PARERGON_PACKAGE_CONFIG)
    include("${CMAKE_CURRENT_LIST_DIR}/../../cmake/PackageCommon.cmake")
    parergon_package_stage(stage)
    file(WRITE "${PARERGON_PACKAGE_WORK_ROOT}/last-stage.txt" "${stage}")
    return()
endif()
if(NOT PARERGON_TEST_SOURCE_DIR OR NOT PARERGON_TEST_BINARY_DIR)
    message(FATAL_ERROR "PARERGON_TEST_SOURCE_DIR and PARERGON_TEST_BINARY_DIR are required.")
endif()

string(RANDOM LENGTH 12 ALPHABET 0123456789abcdef batch)
set(test_root "${PARERGON_TEST_BINARY_DIR}/${batch}")
set(input "${test_root}/input with spaces")
set(work "${test_root}/work with spaces")
set(config "${test_root}/package.cmake")
file(MAKE_DIRECTORY "${input}")
file(WRITE "${config}"
"set(PARERGON_PACKAGE_SOURCE [==[${PARERGON_TEST_SOURCE_DIR}]==])
set(PARERGON_PACKAGE_INPUT [==[${input}]==])
set(PARERGON_PACKAGE_MANIFEST [==[${test_root}/publish.files]==])
set(PARERGON_PACKAGE_RUNTIMECONFIG [==[${test_root}/publish.runtimeconfig.json]==])
set(PARERGON_PACKAGE_WORK_ROOT [==[${work}]==])
set(PARERGON_PACKAGE_OUTPUT [==[${test_root}/output]==])
set(PARERGON_PACKAGE_VERSION 0.1.0)
set(PARERGON_PACKAGE_RUNTIME win-x64)
")

function(run_stage expected_error)
    execute_process(COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PACKAGE_CONFIG=${config}"
        -P "${CMAKE_CURRENT_LIST_FILE}"
        RESULT_VARIABLE result OUTPUT_VARIABLE output ERROR_VARIABLE error)
    if(expected_error)
        if(result STREQUAL "0" OR NOT "${output}${error}" MATCHES "${expected_error}")
            message(FATAL_ERROR "Expected staging rejection '${expected_error}': ${result}\n${output}${error}")
        endif()
    elseif(NOT result STREQUAL "0")
        message(FATAL_ERROR "Valid package staging failed: ${output}${error}")
    endif()
endfunction()

run_stage("Published application is incomplete")
set(published_files
    Parergon.exe
    zh-CN/Parergon.resources.dll
    assets/connectors/cross.svg
    assets/fonts/fonts.json
    assets/logos/logos.json
    assets/samples/samples.json
    assets/samples/default.png
    tools/exiftool-13.59/win_x64/exiftool.exe
    tools/exiftool-13.59/win_x64/exiftool_files/LICENSE
    tools/exiftool-13.59/win_x64/exiftool_files/Licenses_Strawberry_Perl.zip)
file(GLOB bundled_entries RELATIVE "${PARERGON_TEST_SOURCE_DIR}"
    "${PARERGON_TEST_SOURCE_DIR}/templates/*/template.json")
foreach(entry IN LISTS bundled_entries)
    get_filename_component(template_dir "${entry}" DIRECTORY)
    list(APPEND published_files "${entry}" "${template_dir}/preview.png")
endforeach()
foreach(path IN LISTS published_files ITEMS native/watermark_renderer.dll native/watermark_text_measurement.dll tools/parergon-updater.exe)
    get_filename_component(directory "${input}/${path}" DIRECTORY)
    file(MAKE_DIRECTORY "${directory}")
    if(path MATCHES "^templates/.*/preview\\.png$")
        file(COPY_FILE "${PARERGON_TEST_SOURCE_DIR}/${path}" "${input}/${path}")
    elseif(path STREQUAL "assets/samples/default.png")
        file(COPY_FILE "${PARERGON_TEST_SOURCE_DIR}/assets/samples/default.png" "${input}/${path}")
    elseif(path STREQUAL "assets/samples/samples.json")
        file(COPY_FILE "${PARERGON_TEST_SOURCE_DIR}/assets/samples/samples.json" "${input}/${path}")
    else()
        file(WRITE "${input}/${path}" "packaging fixture\n")
    endif()
endforeach()
string(REPLACE ";" "\n" manifest "${published_files}")
file(WRITE "${test_root}/publish.files" "${manifest}\n")

file(WRITE "${input}/obsolete.dll" "old publication artifact\n")
run_stage("runtimeconfig metadata is missing")
file(WRITE "${test_root}/publish.runtimeconfig.json"
    "{\"runtimeOptions\":{\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"10.0.0\"}}}")
run_stage("self-contained .NET publication")
file(WRITE "${test_root}/publish.runtimeconfig.json" "{\"runtimeOptions\":{\"includedFrameworks\":[]}}")
run_stage("self-contained .NET publication")
file(WRITE "${test_root}/publish.runtimeconfig.json"
    "{\"runtimeOptions\":{\"includedFrameworks\":[{\"name\":\"Microsoft.NETCore.App\",\"version\":\"10.0.0\"}]}}")
file(SHA256 "${input}/Parergon.exe" input_hash)

# Validate bundled preview PNG existence & signature.
set(minimal_preview "${input}/templates/minimal/preview.png")
file(WRITE "${minimal_preview}" "not a png")
run_stage("Published template preview is not a valid PNG")
file(REMOVE "${minimal_preview}")
run_stage("Published template preview is missing or invalid")
file(COPY_FILE "${PARERGON_TEST_SOURCE_DIR}/templates/minimal/preview.png" "${minimal_preview}")

# Validate samples.json schema and sample PNG integrity.
file(READ "${PARERGON_TEST_SOURCE_DIR}/assets/samples/samples.json" valid_samples_json)
foreach(invalid_case IN ITEMS version2 missing_default unknown_default unsafe_file not_png empty_samples)
    set(invalid_samples "${valid_samples_json}")
    if(invalid_case STREQUAL "version2")
        string(JSON invalid_samples SET "${invalid_samples}" version 2)
    elseif(invalid_case STREQUAL "missing_default")
        string(JSON invalid_samples REMOVE "${invalid_samples}" defaultSample)
    elseif(invalid_case STREQUAL "unknown_default")
        string(JSON invalid_samples SET "${invalid_samples}" defaultSample "\"absent\"")
    elseif(invalid_case STREQUAL "unsafe_file")
        string(JSON invalid_samples SET "${invalid_samples}" samples default file "\"../default.png\"")
    elseif(invalid_case STREQUAL "not_png")
        string(JSON invalid_samples SET "${invalid_samples}" samples default file "\"default.jpg\"")
    else()
        string(JSON invalid_samples SET "${invalid_samples}" samples "{}")
    endif()
    file(WRITE "${input}/assets/samples/samples.json" "${invalid_samples}")
    run_stage("Sample manifest|Invalid sample PNG")
endforeach()
file(COPY_FILE "${PARERGON_TEST_SOURCE_DIR}/assets/samples/samples.json" "${input}/assets/samples/samples.json")

file(WRITE "${input}/assets/samples/default.png" "corrupt png")
run_stage("Published sample is not a valid PNG")
file(COPY_FILE "${PARERGON_TEST_SOURCE_DIR}/assets/samples/default.png" "${input}/assets/samples/default.png")

set(incomplete_manifest_files ${published_files})
list(REMOVE_ITEM incomplete_manifest_files assets/samples/samples.json)
string(REPLACE ";" "\n" incomplete_manifest "${incomplete_manifest_files}")
file(WRITE "${test_root}/publish.files" "${incomplete_manifest}\n")
run_stage("The current publish manifest does not include")
file(WRITE "${test_root}/publish.files" "${manifest}\n")

# Retired template directories, debug symbols, disallowed runtime files, uppercase Assets/,
# non-runtime docs/schemas, and pruned ExifTool artifacts must all be rejected.
foreach(retired_path IN ITEMS
        "templates-v8/classic_camera/template.json"
        "fixtures/legacy_templates/minimal/template.json"
        "templates-v8\\classic_camera\\template.json"
        "fixtures\\legacy_templates\\minimal\\template.json"
        "assets/template-previews/library-previews.json"
        "assets\\template-previews\\sample.png")
    string(REPLACE "\\" "/" normalized_retired_path "${retired_path}")
    get_filename_component(retired_parent "${input}/${normalized_retired_path}" DIRECTORY)
    file(MAKE_DIRECTORY "${retired_parent}")
    file(WRITE "${input}/${normalized_retired_path}" "retired fixture\n")
    file(WRITE "${test_root}/publish.files" "${manifest}\n${retired_path}\n")
    run_stage("The publication contains retired template data")
endforeach()

foreach(forbidden_case IN ITEMS
        "libSkiaSharp.pdb|must not include debug symbols"
        "Parergon.pdb|must not include debug symbols"
        "createdump.exe|disallowed runtime or diagnostic file"
        "Microsoft.DiaSymReader.Native.amd64.dll|disallowed runtime or diagnostic file"
        "Parergon.deps.json|disallowed runtime or diagnostic file"
        "Parergon.runtimeconfig.json|disallowed runtime or diagnostic file"
        "config/defaults.json|disallowed runtime or diagnostic file"
        "Assets/Fonts/Inter/LICENSE.txt|uppercase Assets/ path"
        "assets/fonts/fonts_conf_readme.md|non-runtime asset documentation"
        "assets/fonts/NotoSansMath-OFL.txt|non-runtime asset documentation"
        "assets/logos/logos.schema.json|non-runtime asset documentation"
        "tools/exiftool-13.59/win_x64/exiftool_files/lib/Image/ExifTool/Geolocation.dat|pruned ExifTool file"
        "tools/exiftool-13.59/win_x64/exiftool_files/lib/Image/ExifTool/TagNames.pod|pruned ExifTool file"
        "tools/exiftool-13.59/win_x64/exiftool_files/lib/Image/ExifTool/Lang/fr.pm|pruned ExifTool file"
        "tools/exiftool-13.59/win_x64/exiftool_files/lib/Image/ExifTool/Writer.pl|pruned ExifTool file")
    string(REPLACE "|" ";" forbidden_parts "${forbidden_case}")
    list(GET forbidden_parts 0 forbidden_path)
    list(GET forbidden_parts 1 forbidden_error)
    file(WRITE "${test_root}/publish.files" "${manifest}\n${forbidden_path}\n")
    run_stage("${forbidden_error}")
endforeach()

file(WRITE "${input}/assets/samples/unregistered.png" "stale unregistered sample")
file(WRITE "${test_root}/publish.files" "${manifest}\nassets/samples/unregistered.png\n")
run_stage("The publication contains an unregistered sample asset")
file(WRITE "${test_root}/publish.files" "${manifest}\n")

run_stage("")
file(READ "${work}/last-stage.txt" first_stage)
foreach(path IN ITEMS LICENSE THIRD_PARTY_NOTICES.md
        licenses/third_party/freetype-2.13.3/docs/FTL.TXT
        licenses/app/Assets/Fonts/Inter/LICENSE.txt
        licenses/app/Assets/Fonts/NotoSansSC/LICENSE.txt
        licenses/app/Assets/Fonts/SourceSerif4/LICENSE.txt
        licenses/app/Assets/Fonts/NotoSerifSC/LICENSE.txt
        licenses/assets/fonts/NotoSansMath-OFL.txt
        assets/connectors/cross.svg
        assets/samples/samples.json
        assets/samples/default.png
        templates/minimal/template.json
        templates/minimal/preview.png
        templates/blur_frame/template.json
        templates/blur_frame/preview.png
        native/watermark_renderer.dll
        native/watermark_text_measurement.dll
        tools/parergon-updater.exe
        tools/package-manifest.txt
        tools/exiftool-13.59/win_x64/exiftool.exe
        tools/exiftool-13.59/win_x64/exiftool_files/LICENSE
        tools/exiftool-13.59/win_x64/exiftool_files/Licenses_Strawberry_Perl.zip)
    if(NOT EXISTS "${first_stage}/${path}")
        message(FATAL_ERROR "Required staged file is missing: ${path}")
    endif()
endforeach()
file(STRINGS "${first_stage}/tools/package-manifest.txt" stage_manifest_entries ENCODING UTF-8)
foreach(expected_entry IN ITEMS
        "Parergon.exe"
        "native/watermark_renderer.dll"
        "native/watermark_text_measurement.dll"
        "tools/parergon-updater.exe"
        "tools/package-manifest.txt"
        "LICENSE"
        "THIRD_PARTY_NOTICES.md")
    if(NOT expected_entry IN_LIST stage_manifest_entries)
        message(FATAL_ERROR "Generated package manifest is missing '${expected_entry}'.")
    endif()
endforeach()
if(EXISTS "${first_stage}/obsolete.dll" OR EXISTS "${first_stage}/assets/samples/unregistered.png"
        OR EXISTS "${first_stage}/config/defaults.json")
    message(FATAL_ERROR "An obsolete, unregistered, or retired file entered the installer.")
endif()

file(WRITE "${first_stage}/Parergon.exe" "simulate signing the staging copy\n")
file(WRITE "${first_stage}/previous-batch-only.txt" "must not leak into another stage\n")
run_stage("")
file(READ "${work}/last-stage.txt" second_stage)
file(SHA256 "${input}/Parergon.exe" unchanged_hash)
file(SHA256 "${second_stage}/Parergon.exe" second_hash)
if(first_stage STREQUAL second_stage OR EXISTS "${second_stage}/previous-batch-only.txt"
        OR NOT input_hash STREQUAL unchanged_hash OR NOT input_hash STREQUAL second_hash)
    message(FATAL_ERROR "Staging modified the publication or reused a previous batch.")
endif()

if(CMAKE_HOST_WIN32)
    execute_process(COMMAND "${CMAKE_COMMAND}" -E env
        --unset=PARERGON_WINDOWS_CERTIFICATE_SHA1 --unset=PARERGON_WINDOWS_TIMESTAMP_URL
        "${CMAKE_COMMAND}" "-DPARERGON_PACKAGE_CONFIG=${config}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/PackageWindows.cmake"
        RESULT_VARIABLE win_pkg_result OUTPUT_VARIABLE win_pkg_output ERROR_VARIABLE win_pkg_error)
    if(NOT win_pkg_result STREQUAL "0")
        message(FATAL_ERROR "Windows portable archive packaging failed: ${win_pkg_output}${win_pkg_error}")
    endif()
    set(win_zip "${test_root}/output/Parergon-0.1.0-win-x64.zip")
    set(win_sha "${win_zip}.sha256")
    if(NOT EXISTS "${win_zip}" OR NOT EXISTS "${win_sha}")
        message(FATAL_ERROR "Expected Windows portable archive and checksum at ${win_zip}.")
    endif()
    file(SHA256 "${win_zip}" win_actual_sha)
    file(READ "${win_sha}" win_sha_text)
    if(NOT win_sha_text STREQUAL "${win_actual_sha}  Parergon-0.1.0-win-x64.zip\n")
        message(FATAL_ERROR "Windows portable archive checksum mismatch: ${win_sha_text}")
    endif()
    execute_process(COMMAND "${CMAKE_COMMAND}" -E tar tf "${win_zip}"
        RESULT_VARIABLE tar_list_result OUTPUT_VARIABLE tar_list_output ERROR_VARIABLE tar_list_error)
    if(NOT tar_list_result STREQUAL "0")
        message(FATAL_ERROR "Failed to inspect Windows portable archive: ${tar_list_output}${tar_list_error}")
    endif()
    foreach(archive_entry IN ITEMS
            "Parergon/Parergon.exe"
            "Parergon/native/watermark_renderer.dll"
            "Parergon/native/watermark_text_measurement.dll"
            "Parergon/tools/parergon-updater.exe"
            "Parergon/tools/package-manifest.txt")
        if(NOT tar_list_output MATCHES "(^|\r?\n)${archive_entry}(\r?\n|$)")
            message(FATAL_ERROR "Windows portable archive missing '${archive_entry}':\n${tar_list_output}")
        endif()
    endforeach()
endif()

execute_process(COMMAND "${CMAKE_COMMAND}"
    "-DPARERGON_TEST_SOURCE_DIR=${PARERGON_TEST_SOURCE_DIR}"
    "-DPARERGON_TEST_BINARY_DIR=${test_root}"
    -P "${CMAKE_CURRENT_LIST_DIR}/MacOSSigningPlanTests.cmake"
    RESULT_VARIABLE signing_plan_result)
if(NOT signing_plan_result STREQUAL "0")
    message(FATAL_ERROR "macOS signing plan regression failed: ${signing_plan_result}.")
endif()

function(check_macos_exiftool_stage)
    file(READ "${config}" macos_config)
    set(config "${test_root}/macos-package.cmake")
    string(REPLACE "win-x64" "osx-arm64" macos_config "${macos_config}")
    string(REPLACE "publish.files" "macos-publish.files" macos_config "${macos_config}")
    file(WRITE "${config}" "${macos_config}")
    set(macos_files ${published_files} Parergon)
    list(FILTER macos_files EXCLUDE REGEX "(Parergon\\.exe|tools/exiftool-13.59/win_x64/)")
    foreach(path IN ITEMS Parergon native/libwatermark_renderer.dylib native/libwatermark_text_measurement.dylib tools/parergon-updater)
        get_filename_component(directory "${input}/${path}" DIRECTORY)
        file(MAKE_DIRECTORY "${directory}")
        file(WRITE "${input}/${path}" "macOS packaging fixture\n")
    endforeach()
    set(exiftool_files
        tools/exiftool-13.59/perl/exiftool.pl
        tools/exiftool-13.59/perl/lib/Image/ExifTool.pm
        tools/exiftool-13.59/perl/lib/File/RandomAccess.pm
        tools/exiftool-13.59/perl/LICENSE)
    foreach(path IN LISTS exiftool_files)
        run_stage("${path}")
        get_filename_component(directory "${input}/${path}" DIRECTORY)
        file(MAKE_DIRECTORY "${directory}")
        file(WRITE "${input}/${path}" "portable ExifTool packaging fixture\n")
    endforeach()
    string(REPLACE ";" "\n" macos_manifest "${macos_files}")
    file(WRITE "${test_root}/macos-publish.files" "${macos_manifest}\n")
    run_stage("The current publish manifest does not include")
    list(APPEND macos_files ${exiftool_files})
    string(REPLACE ";" "\n" macos_manifest "${macos_files}")
    file(WRITE "${test_root}/macos-publish.files" "${macos_manifest}\n")
    foreach(runtime IN ITEMS osx-arm64 osx-x64)
        string(REPLACE "osx-arm64" "${runtime}" runtime_config "${macos_config}")
        file(WRITE "${config}" "${runtime_config}")
        run_stage("")
        file(READ "${work}/last-stage.txt" macos_stage)
        foreach(path IN LISTS exiftool_files)
            if(NOT EXISTS "${macos_stage}/${path}")
                message(FATAL_ERROR "macOS ExifTool file is missing from ${runtime}: ${path}.")
            endif()
        endforeach()
        if(EXISTS "${macos_stage}/tools/exiftool-13.59/win_x64")
            message(FATAL_ERROR "Windows ExifTool runtime entered the ${runtime} installer.")
        endif()
    endforeach()
endfunction()
check_macos_exiftool_stage()

function(check_linux_deb_stage)
    include("${PARERGON_TEST_SOURCE_DIR}/cmake/LinuxDebLayout.cmake")
    file(READ "${config}" linux_config)
    set(config "${test_root}/linux-package.cmake")
    string(REPLACE "win-x64" "linux-x64" linux_config "${linux_config}")
    string(REPLACE "publish.files" "linux-publish.files" linux_config "${linux_config}")
    file(WRITE "${config}" "${linux_config}")

    set(linux_files ${published_files} Parergon)
    list(FILTER linux_files EXCLUDE REGEX "(Parergon\\.exe|tools/exiftool-13.59/win_x64/)")
    set(exiftool_files
        tools/exiftool-13.59/perl/exiftool.pl
        tools/exiftool-13.59/perl/lib/Image/ExifTool.pm
        tools/exiftool-13.59/perl/lib/File/RandomAccess.pm
        tools/exiftool-13.59/perl/LICENSE)
    list(APPEND linux_files ${exiftool_files})
    string(REPLACE ";" "\n" linux_manifest "${linux_files}")
    file(WRITE "${test_root}/linux-publish.files" "${linux_manifest}\n")

    # Missing .so libraries must be rejected before staging completes.
    run_stage("native/libwatermark_renderer\\.so")

    foreach(path IN ITEMS native/libwatermark_renderer.so native/libwatermark_text_measurement.so tools/parergon-updater)
        get_filename_component(directory "${input}/${path}" DIRECTORY)
        file(MAKE_DIRECTORY "${directory}")
        file(WRITE "${input}/${path}" "Linux packaging fixture\n")
    endforeach()

    foreach(runtime IN ITEMS linux-x64 linux-arm64)
        string(REPLACE "linux-x64" "${runtime}" runtime_config "${linux_config}")
        file(WRITE "${config}" "${runtime_config}")
        run_stage("")
        file(READ "${work}/last-stage.txt" linux_stage)
        foreach(path IN LISTS exiftool_files ITEMS Parergon native/libwatermark_renderer.so native/libwatermark_text_measurement.so tools/parergon-updater tools/package-manifest.txt)
            if(NOT EXISTS "${linux_stage}/${path}")
                message(FATAL_ERROR "Linux staged file is missing from ${runtime}: ${path}.")
            endif()
        endforeach()
        if(EXISTS "${linux_stage}/tools/exiftool-13.59/win_x64"
                OR EXISTS "${linux_stage}/native/libwatermark_renderer.dylib")
            message(FATAL_ERROR "Foreign platform artifact entered the ${runtime} installer.")
        endif()

        if(runtime STREQUAL "linux-x64")
            set(_parergon_linux_deb_arch "amd64")
        else()
            set(_parergon_linux_deb_arch "arm64")
        endif()
        set(CMAKE_PROJECT_VERSION "0.1.0")
        set(control_path "${test_root}/control-${runtime}")
        set(desktop_path "${test_root}/parergon-${runtime}.desktop")
        configure_file("${PARERGON_TEST_SOURCE_DIR}/packaging/linux/control.in"
            "${control_path}" @ONLY NEWLINE_STYLE LF)
        configure_file("${PARERGON_TEST_SOURCE_DIR}/packaging/linux/parergon.desktop.in"
            "${desktop_path}" @ONLY NEWLINE_STYLE LF)

        set(deb_root "${test_root}/deb-root-${runtime}")
        parergon_linux_stage_deb_root("${linux_stage}" "${deb_root}"
            "${control_path}" "${desktop_path}" "${PARERGON_TEST_SOURCE_DIR}")
        foreach(deb_path IN ITEMS
                DEBIAN/control
                opt/parergon/Parergon
                opt/parergon/tools/parergon-updater
                opt/parergon/tools/package-manifest.txt
                opt/parergon/native/libwatermark_renderer.so
                opt/parergon/tools/exiftool-13.59/perl/exiftool.pl
                usr/share/applications/parergon.desktop
                usr/share/icons/hicolor/512x512/apps/parergon.png
                usr/share/icons/hicolor/scalable/apps/parergon.svg)
            if(NOT EXISTS "${deb_root}/${deb_path}")
                message(FATAL_ERROR "Linux Debian package layout is missing ${deb_path} for ${runtime}.")
            endif()
        endforeach()
        if(CMAKE_HOST_UNIX AND NOT IS_SYMLINK "${deb_root}/usr/bin/parergon")
            message(FATAL_ERROR "Linux Debian package layout is missing /usr/bin/parergon symlink.")
        endif()
    endforeach()

    string(REPLACE "linux-x64" "freebsd-x64" unsupported_config "${linux_config}")
    file(WRITE "${config}" "${unsupported_config}")
    run_stage("Unsupported packaging runtime identifier")
endfunction()
check_linux_deb_stage()

execute_process(COMMAND "${CMAKE_COMMAND}"
    "-DPARERGON_TEST_SOURCE_DIR=${PARERGON_TEST_SOURCE_DIR}"
    "-DPARERGON_TEST_BINARY_DIR=${test_root}"
    -P "${CMAKE_CURRENT_LIST_DIR}/UnifiedTemplateStagingTests.cmake"
    RESULT_VARIABLE unified_template_result)
if(NOT unified_template_result STREQUAL "0")
    message(FATAL_ERROR "Unified template staging regression failed: ${unified_template_result}.")
endif()

if(CMAKE_HOST_APPLE)
    include("${CMAKE_CURRENT_LIST_DIR}/MacOSBundleTests.cmake")
endif()
message(STATUS "Package staging checks passed: incomplete input, self-contained runtime, licenses, samples.json & self-contained template preview validation, retired-data rejection, isolation, macOS ExifTool deployment and optional signing.")
