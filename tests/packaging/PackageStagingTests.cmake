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
        Parergon.dll Parergon.exe Parergon.deps.json
        config/defaults.json
        templates/minimal/template.json assets/fonts/fonts.json
        assets/logos/logos.json assets/icons/icons.json assets/template-previews/previews.json
        tools/exiftool-13.59/win_x64/exiftool.exe
        tools/exiftool-13.59/win_x64/exiftool_files/LICENSE)
foreach(path IN LISTS published_files ITEMS watermark_renderer.dll watermark_text_measurement.dll)
    get_filename_component(directory "${input}/${path}" DIRECTORY)
    file(MAKE_DIRECTORY "${directory}")
    file(WRITE "${input}/${path}" "packaging fixture\n")
endforeach()
string(REPLACE ";" "\n" manifest "${published_files};Parergon.runtimeconfig.json")
file(WRITE "${test_root}/publish.files" "${manifest}\n")
file(WRITE "${input}/assets/template-previews/previews.json" "{\"previews\":[{\"file\":\"generated.png\"}]}")
file(WRITE "${input}/assets/template-previews/generated.png" "generated preview fixture\n")
file(WRITE "${input}/obsolete.dll" "old publication artifact\n")
file(WRITE "${input}/Parergon.runtimeconfig.json"
    "{\"runtimeOptions\":{\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"10.0.0\"}}}")
run_stage("self-contained .NET publication")
file(WRITE "${input}/Parergon.runtimeconfig.json" "{\"runtimeOptions\":{\"includedFrameworks\":[]}}")
run_stage("self-contained .NET publication")
file(WRITE "${input}/Parergon.runtimeconfig.json"
    "{\"runtimeOptions\":{\"includedFrameworks\":[{\"name\":\"Microsoft.NETCore.App\",\"version\":\"10.0.0\"}]}}")
file(SHA256 "${input}/Parergon.exe" input_hash)
run_stage("")
file(READ "${work}/last-stage.txt" first_stage)
foreach(path IN ITEMS LICENSE THIRD_PARTY_NOTICES.md
        config/defaults.json
        licenses/third_party/freetype-2.13.3/docs/FTL.TXT
        licenses/app/Assets/Fonts/Inter/LICENSE.txt
        assets/template-previews/generated.png
        tools/exiftool-13.59/win_x64/exiftool.exe)
    if(NOT EXISTS "${first_stage}/${path}")
        message(FATAL_ERROR "Required staged file is missing: ${path}")
    endif()
endforeach()
if(EXISTS "${first_stage}/obsolete.dll")
    message(FATAL_ERROR "An obsolete file absent from the current manifest entered the installer.")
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
    # Signing policy must fail before a compiler or certificate is used.
    file(APPEND "${config}"
        "set(PARERGON_PACKAGE_ISCC [==[${CMAKE_COMMAND}]==])\nset(PARERGON_PACKAGE_REQUIRE_SIGNING ON)\n")
    execute_process(COMMAND "${CMAKE_COMMAND}" -E env
        --unset=PARERGON_WINDOWS_CERTIFICATE_SHA1 --unset=PARERGON_WINDOWS_TIMESTAMP_URL
        "${CMAKE_COMMAND}" "-DPARERGON_PACKAGE_CONFIG=${config}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/PackageWindows.cmake"
        RESULT_VARIABLE signing_result OUTPUT_VARIABLE signing_output ERROR_VARIABLE signing_error)
    if(signing_result STREQUAL "0" OR NOT signing_error MATCHES "Distribution signing requires")
        message(FATAL_ERROR "Required signing was not enforced: ${signing_output}${signing_error}")
    endif()
endif()
message(STATUS "Package staging checks passed: incomplete input, self-contained runtime, licenses, generated previews, obsolete files, isolation and signing policy.")
