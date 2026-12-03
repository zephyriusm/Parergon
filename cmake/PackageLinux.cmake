include("${CMAKE_CURRENT_LIST_DIR}/PackageCommon.cmake")
include("${CMAKE_CURRENT_LIST_DIR}/LinuxDebLayout.cmake")
if(NOT CMAKE_HOST_UNIX OR CMAKE_HOST_APPLE OR NOT PARERGON_PACKAGE_RUNTIME MATCHES "^linux-(x64|arm64)$")
    message(FATAL_ERROR "Linux packaging must run on Linux with a linux-x64 or linux-arm64 publication.")
endif()
if(NOT EXISTS "${PARERGON_PACKAGE_DPKG_DEB}")
    message(FATAL_ERROR "Install dpkg-deb and reconfigure with PARERGON_DPKG_DEB_EXECUTABLE set to dpkg-deb.")
endif()

parergon_package_stage(stage)

# Exercise the same interpreter and bundled path used by the application before
# sealing the Debian package. A script without its portable modules cannot ship.
parergon_package_run(/usr/bin/perl
    "${stage}/tools/exiftool-13.59/perl/exiftool.pl" -ver)

get_filename_component(batch_directory "${stage}" DIRECTORY)
set(deb_root "${batch_directory}/deb-root")
parergon_linux_stage_deb_root(
    "${stage}"
    "${deb_root}"
    "${PARERGON_PACKAGE_LINUX_CONTROL}"
    "${PARERGON_PACKAGE_LINUX_DESKTOP}"
    "${PARERGON_PACKAGE_SOURCE}")

set(deb_name "Parergon-${PARERGON_PACKAGE_VERSION}-${PARERGON_PACKAGE_RUNTIME}.deb")
set(deb_file "${batch_directory}/${deb_name}")
message(STATUS "Building Debian package: ${deb_name}")
parergon_package_run("${PARERGON_PACKAGE_DPKG_DEB}" --build --root-owner-group "${deb_root}" "${deb_file}")
file(COPY "${deb_file}" DESTINATION "${PARERGON_PACKAGE_OUTPUT}")
parergon_package_checksum("${PARERGON_PACKAGE_OUTPUT}/${deb_name}")
