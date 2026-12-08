include("${CMAKE_CURRENT_LIST_DIR}/PackageCommon.cmake")
if(NOT CMAKE_HOST_WIN32 OR NOT PARERGON_PACKAGE_RUNTIME STREQUAL "win-x64")
    message(FATAL_ERROR "Windows x64 packaging must run on Windows with a win-x64 publication.")
endif()

set(certificate "$ENV{PARERGON_WINDOWS_CERTIFICATE_SHA1}")
set(timestamp_url "$ENV{PARERGON_WINDOWS_TIMESTAMP_URL}")
if(certificate)
    if(NOT certificate MATCHES "^[0-9A-Fa-f]+$" OR NOT timestamp_url MATCHES "^https?://[^ \"\r\n]+$")
        message(FATAL_ERROR "Set a hexadecimal PARERGON_WINDOWS_CERTIFICATE_SHA1 and a PARERGON_WINDOWS_TIMESTAMP_URL.")
    endif()
    find_program(signtool NAMES signtool.exe signtool REQUIRED)
endif()

parergon_package_stage(stage)
if(certificate)
    # 仅显式签名项目自研二进制，第三方上游二进制保持原样。
    foreach(binary IN ITEMS
            Parergon.exe
            Parergon.dll
            Parergon.Updates.dll
            watermark_renderer.dll
            watermark_text_measurement.dll
            parergon-updater.exe)
        parergon_package_run("${signtool}" sign /sha1 "${certificate}" /fd SHA256
            /tr "${timestamp_url}" /td SHA256 "${stage}/${binary}")
    endforeach()
endif()

set(archive_name "Parergon-${PARERGON_PACKAGE_VERSION}-${PARERGON_PACKAGE_RUNTIME}.zip")
get_filename_component(batch_directory "${stage}" DIRECTORY)
set(archive_root "${batch_directory}/archive")
set(archive_dir "${archive_root}/Parergon")
set(archive_path "${batch_directory}/${archive_name}")

file(MAKE_DIRECTORY "${archive_dir}")
file(COPY "${stage}/" DESTINATION "${archive_dir}")

message(STATUS "Creating Windows portable archive: ${archive_name}")
execute_process(
    COMMAND "${CMAKE_COMMAND}" -E tar cf "${archive_path}" --format=zip -- Parergon
    WORKING_DIRECTORY "${archive_root}"
    RESULT_VARIABLE tar_result
)
if(NOT tar_result STREQUAL "0")
    message(FATAL_ERROR "Failed to create Windows portable archive ${archive_name} (${tar_result}).")
endif()

file(COPY "${archive_path}" DESTINATION "${PARERGON_PACKAGE_OUTPUT}")
parergon_package_checksum("${PARERGON_PACKAGE_OUTPUT}/${archive_name}")
