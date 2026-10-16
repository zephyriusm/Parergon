include("${CMAKE_CURRENT_LIST_DIR}/PackageCommon.cmake")
if(NOT CMAKE_HOST_WIN32 OR NOT PARERGON_PACKAGE_RUNTIME STREQUAL "win-x64")
    message(FATAL_ERROR "Windows x64 packaging must run on Windows with a win-x64 publication.")
endif()
if(NOT EXISTS "${PARERGON_PACKAGE_ISCC}")
    message(FATAL_ERROR "Install Inno Setup 6.3+ and reconfigure with PARERGON_ISCC_EXECUTABLE set to ISCC.exe.")
endif()

set(certificate "$ENV{PARERGON_WINDOWS_CERTIFICATE_SHA1}")
set(timestamp_url "$ENV{PARERGON_WINDOWS_TIMESTAMP_URL}")
set(sign_arguments "")
set(package_suffix "-unsigned")
if(certificate)
    if(NOT certificate MATCHES "^[0-9A-Fa-f]+$" OR NOT timestamp_url MATCHES "^https?://[^ \"\r\n]+$")
        message(FATAL_ERROR "Set a hexadecimal PARERGON_WINDOWS_CERTIFICATE_SHA1 and a PARERGON_WINDOWS_TIMESTAMP_URL.")
    endif()
    find_program(signtool NAMES signtool.exe signtool REQUIRED)
    set(package_suffix "")
elseif(PARERGON_PACKAGE_REQUIRE_SIGNING)
    message(FATAL_ERROR "Distribution signing requires PARERGON_WINDOWS_CERTIFICATE_SHA1 and PARERGON_WINDOWS_TIMESTAMP_URL.")
else()
    message(WARNING "Creating an unsigned Windows installer for testing.")
endif()

parergon_package_stage(stage)
if(certificate)
    file(GLOB_RECURSE binaries LIST_DIRECTORIES FALSE "${stage}/*.exe" "${stage}/*.dll")
    foreach(binary IN LISTS binaries)
        # Preserve upstream Authenticode signatures where they are already valid.
        execute_process(COMMAND "${signtool}" verify /pa "${binary}"
            RESULT_VARIABLE verification OUTPUT_QUIET ERROR_QUIET)
        if(NOT verification STREQUAL "0")
            parergon_package_run("${signtool}" sign /sha1 "${certificate}" /fd SHA256
                /tr "${timestamp_url}" /td SHA256 "${binary}")
        endif()
    endforeach()
    list(APPEND sign_arguments /DSignedPackage=1
        "/Sparergon=$q${signtool}$q sign /sha1 ${certificate} /fd SHA256 /tr $q${timestamp_url}$q /td SHA256 $f")
endif()

set(filename "Parergon-${PARERGON_PACKAGE_VERSION}-${PARERGON_PACKAGE_RUNTIME}-setup${package_suffix}")
get_filename_component(batch_directory "${stage}" DIRECTORY)
set(output_directory "${batch_directory}/installer")
message(STATUS "Compiling Windows installer: ${filename}")
parergon_package_run("${PARERGON_PACKAGE_ISCC}" /Q
    "/DSourceDirectory=${stage}"
    "/DOutputDirectory=${output_directory}"
    "/DOutputFilename=${filename}"
    "/DAppVersion=${PARERGON_PACKAGE_VERSION}"
    "/DIconFile=${PARERGON_PACKAGE_SOURCE}/branding/zephyrius_yuanjiao_logo.ico"
    ${sign_arguments}
    "${PARERGON_PACKAGE_SOURCE}/packaging/windows/Parergon.iss")
if(certificate)
    parergon_package_run("${signtool}" verify /pa "${output_directory}/${filename}.exe")
endif()
file(COPY "${output_directory}/${filename}.exe" DESTINATION "${PARERGON_PACKAGE_OUTPUT}")
parergon_package_checksum("${PARERGON_PACKAGE_OUTPUT}/${filename}.exe")
