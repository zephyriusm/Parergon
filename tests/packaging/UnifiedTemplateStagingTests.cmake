cmake_minimum_required(VERSION 3.25)

if(NOT PARERGON_TEST_SOURCE_DIR OR NOT PARERGON_TEST_BINARY_DIR)
    message(FATAL_ERROR "PARERGON_TEST_SOURCE_DIR and PARERGON_TEST_BINARY_DIR are required.")
endif()

string(RANDOM LENGTH 10 ALPHABET 0123456789abcdef batch)
set(test_root "${PARERGON_TEST_BINARY_DIR}/unified-template-staging-${batch}")
set(templates_copy "${test_root}/templates copy")
set(destination "${test_root}/templates stage")
file(MAKE_DIRECTORY "${templates_copy}")

# Copy bundled templates (each containing template.json and preview.png).
file(GLOB bundled_templates LIST_DIRECTORIES false
    "${PARERGON_TEST_SOURCE_DIR}/templates/*/template.json")
list(LENGTH bundled_templates template_count)
if(NOT template_count EQUAL 7)
    message(FATAL_ERROR "Expected 7 bundled templates, found ${template_count}.")
endif()
foreach(template_file IN LISTS bundled_templates)
    get_filename_component(template_dir "${template_file}" DIRECTORY)
    get_filename_component(template_name "${template_dir}" NAME)
    file(MAKE_DIRECTORY "${templates_copy}/${template_name}")
    file(COPY_FILE "${template_file}" "${templates_copy}/${template_name}/template.json")
    file(COPY_FILE "${template_dir}/preview.png" "${templates_copy}/${template_name}/preview.png")
endforeach()

set(preview_config "${test_root}/preview.cmake")
file(WRITE "${preview_config}"
    "set(PARERGON_PREVIEW_REPOSITORY [==[${PARERGON_TEST_SOURCE_DIR}]==])\n"
    "set(PARERGON_PREVIEW_TEMPLATES_DIR [==[${templates_copy}]==])\n"
    "set(PARERGON_PREVIEW_SAMPLES [==[${test_root}/absent-samples.json]==])\n"
    "set(PARERGON_PREVIEW_MANAGED_DIR [==[${test_root}/absent-managed]==])\n"
    "set(PARERGON_PREVIEW_RENDERER [==[${test_root}/absent-renderer]==])\n"
    "set(PARERGON_PREVIEW_TEXT_MEASUREMENT [==[${test_root}/absent-text]==])\n"
    "set(PARERGON_PREVIEW_DOTNET [==[dotnet]==])\n"
    "set(PARERGON_PREVIEW_RUNNER_ROOT [==[${test_root}/runner]==])\n")

# Complete self-contained previews skip runner assembly & dotnet execution.
execute_process(COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${preview_config}"
    -P "${PARERGON_TEST_SOURCE_DIR}/cmake/EnsureTemplatePreviews.cmake"
    RESULT_VARIABLE ensure_result OUTPUT_VARIABLE ensure_output ERROR_VARIABLE ensure_error)
if(NOT ensure_result STREQUAL "0" OR NOT ensure_output MATCHES "Built-in template previews are ready")
    message(FATAL_ERROR "Complete self-contained previews must skip generation: ${ensure_output}${ensure_error}")
endif()

# SyncTemplatePreviews copies template.json + preview.png into output templates directory.
execute_process(COMMAND "${CMAKE_COMMAND}"
    "-DPARERGON_PREVIEW_TEMPLATES_DIR=${templates_copy}"
    "-DPARERGON_PREVIEW_DESTINATION=${destination}"
    -P "${PARERGON_TEST_SOURCE_DIR}/cmake/SyncTemplatePreviews.cmake"
    RESULT_VARIABLE sync_result OUTPUT_VARIABLE sync_output ERROR_VARIABLE sync_error)
if(NOT sync_result STREQUAL "0")
    message(FATAL_ERROR "SyncTemplatePreviews failed: ${sync_output}${sync_error}")
endif()
foreach(template_file IN LISTS bundled_templates)
    get_filename_component(template_dir "${template_file}" DIRECTORY)
    get_filename_component(template_name "${template_dir}" NAME)
    foreach(rel IN ITEMS template.json preview.png)
        file(SHA256 "${templates_copy}/${template_name}/${rel}" expected_hash)
        file(SHA256 "${destination}/${template_name}/${rel}" actual_hash)
        if(NOT expected_hash STREQUAL actual_hash)
            message(FATAL_ERROR "SyncTemplatePreviews altered ${template_name}/${rel}.")
        endif()
    endforeach()
endforeach()

# Missing or corrupt preview.png must fail fast when samples/runner are unavailable (cannot silently pass).
file(WRITE "${templates_copy}/minimal/preview.png" "corrupt png bytes")
execute_process(COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PREVIEW_CONFIG=${preview_config}"
    -P "${PARERGON_TEST_SOURCE_DIR}/cmake/EnsureTemplatePreviews.cmake"
    RESULT_VARIABLE corrupt_result OUTPUT_VARIABLE corrupt_output ERROR_VARIABLE corrupt_error)
if(corrupt_result STREQUAL "0" OR NOT "${corrupt_output}${corrupt_error}" MATCHES "Sample photo manifest is missing")
    message(FATAL_ERROR "Corrupt preview.png was wrongly treated as ready: ${corrupt_output}${corrupt_error}")
endif()
execute_process(COMMAND "${CMAKE_COMMAND}"
    "-DPARERGON_PREVIEW_TEMPLATES_DIR=${templates_copy}"
    "-DPARERGON_PREVIEW_DESTINATION=${destination}"
    -P "${PARERGON_TEST_SOURCE_DIR}/cmake/SyncTemplatePreviews.cmake"
    RESULT_VARIABLE sync_corrupt_result OUTPUT_VARIABLE sync_corrupt_output ERROR_VARIABLE sync_corrupt_error)
if(sync_corrupt_result STREQUAL "0" OR NOT "${sync_corrupt_output}${sync_corrupt_error}" MATCHES "Invalid PNG header")
    message(FATAL_ERROR "SyncTemplatePreviews accepted a corrupt PNG: ${sync_corrupt_output}${sync_corrupt_error}")
endif()

# Retired directory cleanup and symbolic-link guards.
set(application_output "${test_root}/application output")
file(MAKE_DIRECTORY "${application_output}/templates/classic_camera" "${application_output}/templates-v8/minimal")
file(WRITE "${application_output}/templates/classic_camera/template.json" "current template")
file(WRITE "${application_output}/templates-v8/minimal/template.json" "retired output")
file(WRITE "${application_output}/Parergon.dll" "application")
file(SHA256 "${application_output}/templates/classic_camera/template.json" template_before)
file(SHA256 "${application_output}/Parergon.dll" application_before)
foreach(attempt RANGE 1 2)
    execute_process(COMMAND "${CMAKE_COMMAND}" "-DPARERGON_TEMPLATE_OUTPUT=${application_output}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/RemoveRetiredTemplateDirectory.cmake"
        RESULT_VARIABLE retirement_result OUTPUT_VARIABLE retirement_output ERROR_VARIABLE retirement_error)
    if(NOT retirement_result STREQUAL "0" OR EXISTS "${application_output}/templates-v8")
        message(FATAL_ERROR "Retired output cleanup failed or was not idempotent: ${retirement_output}${retirement_error}")
    endif()
endforeach()
file(SHA256 "${application_output}/templates/classic_camera/template.json" template_after)
file(SHA256 "${application_output}/Parergon.dll" application_after)
if(NOT template_before STREQUAL template_after OR NOT application_before STREQUAL application_after)
    message(FATAL_ERROR "Retired output cleanup changed current templates or application files.")
endif()
execute_process(COMMAND "${CMAKE_COMMAND}" "-DPARERGON_TEMPLATE_OUTPUT=${test_root}/absent output"
    -P "${PARERGON_TEST_SOURCE_DIR}/cmake/RemoveRetiredTemplateDirectory.cmake"
    RESULT_VARIABLE absent_result OUTPUT_VARIABLE absent_output ERROR_VARIABLE absent_error)
if(absent_result STREQUAL "0" OR NOT "${absent_output}${absent_error}" MATCHES "existing application output")
    message(FATAL_ERROR "Retired output cleanup must reject a missing application root.")
endif()

set(outside "${test_root}/outside application output")
file(MAKE_DIRECTORY "${outside}")
file(WRITE "${outside}/keep.txt" "outside data")
file(SHA256 "${outside}/keep.txt" outside_before)
file(CREATE_LINK "${outside}" "${application_output}/templates-v8" SYMBOLIC RESULT link_result)
if(link_result STREQUAL "0")
    execute_process(COMMAND "${CMAKE_COMMAND}" "-DPARERGON_TEMPLATE_OUTPUT=${application_output}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/RemoveRetiredTemplateDirectory.cmake"
        RESULT_VARIABLE escape_result OUTPUT_VARIABLE escape_output ERROR_VARIABLE escape_error)
    string(REGEX REPLACE "[ \t\r\n]+" " " escape_message "${escape_output}${escape_error}")
    if(escape_result STREQUAL "0" OR NOT escape_message MATCHES "symbolic link|resolves outside"
            OR NOT IS_SYMLINK "${application_output}/templates-v8" OR NOT EXISTS "${outside}/keep.txt")
        message(FATAL_ERROR "Retired output cleanup must preserve an escaping symbolic-link target.")
    endif()
    set(nested_output "${test_root}/nested link output")
    file(MAKE_DIRECTORY "${nested_output}/templates-v8/keep")
    file(WRITE "${nested_output}/templates-v8/keep/template.json" "unchanged retired file")
    file(CREATE_LINK "${outside}" "${nested_output}/templates-v8/linked" SYMBOLIC RESULT nested_link_result)
    if(NOT nested_link_result STREQUAL "0")
        message(FATAL_ERROR "Could not create the nested directory link fixture: ${nested_link_result}")
    endif()
    execute_process(COMMAND "${CMAKE_COMMAND}" "-DPARERGON_TEMPLATE_OUTPUT=${nested_output}"
        -P "${PARERGON_TEST_SOURCE_DIR}/cmake/RemoveRetiredTemplateDirectory.cmake"
        RESULT_VARIABLE nested_result OUTPUT_VARIABLE nested_stdout ERROR_VARIABLE nested_stderr)
    string(REGEX REPLACE "[ \t\r\n]+" " " nested_message "${nested_stdout}${nested_stderr}")
    if(nested_result STREQUAL "0" OR NOT nested_message MATCHES "contains a symbolic link"
            OR NOT EXISTS "${nested_output}/templates-v8/keep/template.json" OR NOT EXISTS "${outside}/keep.txt")
        message(FATAL_ERROR "Retired output cleanup must reject nested links before deleting any files.")
    endif()
    file(SHA256 "${outside}/keep.txt" outside_after)
    if(NOT outside_before STREQUAL outside_after)
        message(FATAL_ERROR "Retired output cleanup changed data outside its target directory.")
    endif()
else()
    message(STATUS "Symbolic-link cleanup guard fixture is unavailable on this host: ${link_result}")
endif()
message(STATUS "Unified template staging checks passed: self-contained preview readiness, sync, corruption guard, cleanup and path boundaries.")
