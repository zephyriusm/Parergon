cmake_minimum_required(VERSION 3.25)
include("${PARERGON_PREVIEW_CONFIG}")
include("${PARERGON_PREVIEW_SCRIPTS_DIR}/TemplatePreviewCache.cmake")

file(MAKE_DIRECTORY "${PARERGON_PREVIEW_CACHE_ROOT}")
file(LOCK "${PARERGON_PREVIEW_CACHE_ROOT}/generation.lock" GUARD PROCESS TIMEOUT 120)
parergon_preview_input_hash(input_hash)
parergon_preview_read_state(cached_input cached_directory cached_files)
if(cached_input STREQUAL input_hash)
    message(STATUS "Template previews are up to date (${input_hash}).")
    return()
endif()

# A new batch never overwrites an older cache or source asset. Failed batches
# remain available for diagnosis; only a fully checked batch becomes current.
string(RANDOM LENGTH 12 ALPHABET 0123456789abcdef nonce)
set(batch "${input_hash}-${nonce}")
set(output "${PARERGON_PREVIEW_CACHE_ROOT}/${batch}")
set(runner "${PARERGON_PREVIEW_RUNNER_ROOT}/${batch}")
file(MAKE_DIRECTORY "${runner}")
parergon_preview_runtime_files(runtime_files)
foreach(path IN LISTS runtime_files)
    get_filename_component(parent "${path}" DIRECTORY)
    file(MAKE_DIRECTORY "${runner}/${parent}")
    file(COPY_FILE "${PARERGON_PREVIEW_MANAGED_DIR}/${path}" "${runner}/${path}")
endforeach()
foreach(group IN ITEMS fonts logos icons)
    file(COPY "${PARERGON_PREVIEW_REPOSITORY}/assets/${group}" DESTINATION "${runner}/assets")
endforeach()
file(MAKE_DIRECTORY "${runner}/config")
file(COPY_FILE "${PARERGON_PREVIEW_REPOSITORY}/config/defaults.json" "${runner}/config/defaults.json")
foreach(path IN ITEMS "${PARERGON_PREVIEW_RENDERER}" "${PARERGON_PREVIEW_TEXT_MEASUREMENT}")
    get_filename_component(name "${path}" NAME)
    file(COPY_FILE "${path}" "${runner}/${name}")
endforeach()

message(STATUS "Generating template previews (${input_hash}).")
execute_process(
    COMMAND "${PARERGON_PREVIEW_DOTNET}" "${runner}/Parergon.dll"
        generate-template-previews
        --source "${PARERGON_PREVIEW_SOURCE}"
        --source-manifest "${PARERGON_PREVIEW_SOURCE_MANIFEST}"
        --templates "${PARERGON_PREVIEW_TEMPLATES_DIR}"
        --output "${output}"
    WORKING_DIRECTORY "${PARERGON_PREVIEW_REPOSITORY}"
    RESULT_VARIABLE generation_result
)
if(NOT generation_result EQUAL 0)
    message(FATAL_ERROR "Template preview generation failed (${generation_result}); no batch was committed.")
endif()
parergon_preview_output_inventory("${output}" output_hash output_files)
if(NOT output_hash)
    message(FATAL_ERROR "The generated template preview batch is incomplete or invalid: ${output}")
endif()
parergon_preview_input_hash(final_input_hash)
if(NOT final_input_hash STREQUAL input_hash)
    message(FATAL_ERROR "Template preview inputs changed during generation. Build again to create a consistent batch.")
endif()
file(WRITE "${PARERGON_PREVIEW_CACHE_ROOT}/state.json"
    "{\n  \"version\": 1,\n  \"inputHash\": \"${input_hash}\",\n  \"cachedDirectory\": \"${batch}\",\n  \"outputHash\": \"${output_hash}\"\n}\n")
message(STATUS "Generated template previews: ${output}")
