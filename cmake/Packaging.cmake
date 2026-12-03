if(NOT PARERGON_SELF_CONTAINED)
    message(FATAL_ERROR "Installer targets require PARERGON_SELF_CONTAINED=ON.")
endif()

set(PARERGON_PACKAGE_OUTPUT_ROOT "${PARERGON_OUTPUT_ROOT}/packages" CACHE PATH
    "Directory for platform installers and SHA-256 checksums")
get_filename_component(PARERGON_PACKAGE_OUTPUT_ROOT "${PARERGON_PACKAGE_OUTPUT_ROOT}"
    ABSOLUTE BASE_DIR "${CMAKE_SOURCE_DIR}")
set(PARERGON_PACKAGE_RUNTIME_LIBRARIES "")

if(WIN32 AND PARERGON_RUNTIME_IDENTIFIER STREQUAL "win-x64")
    find_program(PARERGON_ISCC_EXECUTABLE NAMES ISCC.exe ISCC
        HINTS
            "$ENV{ProgramFiles}/Inno Setup 7"
            "$ENV{ProgramFiles\(x86\)}/Inno Setup 7"
            "$ENV{ProgramFiles}/Inno Setup 6"
            "$ENV{ProgramFiles\(x86\)}/Inno Setup 6"
    )
    if(NOT PARERGON_ISCC_EXECUTABLE)
        message(WARNING
            "Inno Setup 6.3+ was not found. Publishing is available, but parergon_package "
            "requires ISCC on PATH or -DPARERGON_ISCC_EXECUTABLE=<path>.")
    endif()
    if(MSVC)
        # Stage the redistributable CRT beside the app, without installing it on
        # the build machine or changing the native libraries' runtime linkage.
        set(CMAKE_INSTALL_SYSTEM_RUNTIME_LIBS_SKIP TRUE)
        include(InstallRequiredSystemLibraries)
        set(PARERGON_PACKAGE_RUNTIME_LIBRARIES "${CMAKE_INSTALL_SYSTEM_RUNTIME_LIBS}")
        if(NOT PARERGON_PACKAGE_RUNTIME_LIBRARIES)
            message(FATAL_ERROR "The MSVC redistributable runtime files were not found.")
        endif()
    endif()
    set(_parergon_package_script "PackageWindows.cmake")
elseif(APPLE AND PARERGON_RUNTIME_IDENTIFIER MATCHES "^osx-(arm64|x64)$")
    set(PARERGON_MACOS_BUNDLE_IDENTIFIER "com.zephyriusm.parergon" CACHE STRING
        "Stable macOS application bundle identifier")
    set(_parergon_macos_minimum_system_version "")
    if(CMAKE_OSX_DEPLOYMENT_TARGET)
        set(_parergon_macos_minimum_system_version
            "    <key>LSMinimumSystemVersion</key>\n    <string>${CMAKE_OSX_DEPLOYMENT_TARGET}</string>")
    endif()
    configure_file("${CMAKE_SOURCE_DIR}/packaging/macos/Info.plist.in"
        "${CMAKE_BINARY_DIR}/packaging/Info.plist" @ONLY)
    set(_parergon_package_script "PackageMacOS.cmake")
elseif(UNIX AND NOT APPLE AND PARERGON_RUNTIME_IDENTIFIER MATCHES "^linux-(x64|arm64)$")
    find_program(PARERGON_DPKG_DEB_EXECUTABLE NAMES dpkg-deb)
    if(NOT PARERGON_DPKG_DEB_EXECUTABLE)
        message(WARNING
            "dpkg-deb was not found. Publishing is available, but parergon_package "
            "requires dpkg-deb on PATH or -DPARERGON_DPKG_DEB_EXECUTABLE=<path>.")
    endif()
    if(PARERGON_RUNTIME_IDENTIFIER STREQUAL "linux-x64")
        set(_parergon_linux_deb_arch "amd64")
    else()
        set(_parergon_linux_deb_arch "arm64")
    endif()
    configure_file("${CMAKE_SOURCE_DIR}/packaging/linux/control.in"
        "${CMAKE_BINARY_DIR}/packaging/control" @ONLY NEWLINE_STYLE LF)
    configure_file("${CMAKE_SOURCE_DIR}/packaging/linux/parergon.desktop.in"
        "${CMAKE_BINARY_DIR}/packaging/parergon.desktop" @ONLY NEWLINE_STYLE LF)
    set(_parergon_package_script "PackageLinux.cmake")
else()
    message(FATAL_ERROR "Installer targets support win-x64, osx-arm64, osx-x64, linux-x64 and linux-arm64.")
endif()

set(_parergon_package_config "${CMAKE_BINARY_DIR}/packaging/$<CONFIG>.cmake")
file(GENERATE OUTPUT "${_parergon_package_config}" CONTENT
"set(PARERGON_PACKAGE_SOURCE [==[${CMAKE_SOURCE_DIR}]==])
set(PARERGON_PACKAGE_INPUT [==[${PARERGON_PUBLISH_OUTPUT_DIR}]==])
set(PARERGON_PACKAGE_MANIFEST [==[${PARERGON_PUBLISH_MANIFEST}]==])
set(PARERGON_PACKAGE_WORK_ROOT [==[${CMAKE_BINARY_DIR}/packaging/$<CONFIG>]==])
set(PARERGON_PACKAGE_OUTPUT [==[${PARERGON_PACKAGE_OUTPUT_ROOT}/${parergon_configuration}/${PARERGON_RUNTIME_IDENTIFIER}]==])
set(PARERGON_PACKAGE_VERSION [==[${CMAKE_PROJECT_VERSION}]==])
set(PARERGON_PACKAGE_RUNTIME [==[${PARERGON_RUNTIME_IDENTIFIER}]==])
set(PARERGON_PACKAGE_RUNTIME_LIBRARIES [==[${PARERGON_PACKAGE_RUNTIME_LIBRARIES}]==])
set(PARERGON_PACKAGE_ISCC [==[${PARERGON_ISCC_EXECUTABLE}]==])
set(PARERGON_PACKAGE_INFO_PLIST [==[${CMAKE_BINARY_DIR}/packaging/Info.plist]==])
set(PARERGON_PACKAGE_DPKG_DEB [==[${PARERGON_DPKG_DEB_EXECUTABLE}]==])
set(PARERGON_PACKAGE_LINUX_CONTROL [==[${CMAKE_BINARY_DIR}/packaging/control]==])
set(PARERGON_PACKAGE_LINUX_DESKTOP [==[${CMAKE_BINARY_DIR}/packaging/parergon.desktop]==])
")

add_custom_target(parergon_package
    COMMAND "${CMAKE_COMMAND}" "-DPARERGON_PACKAGE_CONFIG=${_parergon_package_config}"
        -P "${CMAKE_SOURCE_DIR}/cmake/${_parergon_package_script}"
    COMMENT "Packaging Parergon for ${PARERGON_RUNTIME_IDENTIFIER}"
    USES_TERMINAL
    VERBATIM
)
add_dependencies(parergon_package parergon_publish)
message(STATUS "Parergon installers: ${PARERGON_PACKAGE_OUTPUT_ROOT}")
