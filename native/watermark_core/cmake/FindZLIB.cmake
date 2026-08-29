# This module is intentionally limited to configuring the vendored libpng
# subproject. zlibstatic is created first by the parent CMakeLists.txt.
if(NOT TARGET zlibstatic)
    message(FATAL_ERROR "Watermark's local zlib target must exist before configuring libpng.")
endif()

if(NOT TARGET ZLIB::ZLIB)
    add_library(ZLIB::ZLIB ALIAS zlibstatic)
endif()

set(ZLIB_FOUND TRUE)
set(ZLIB_VERSION "1.3.2")
set(ZLIB_VERSION_STRING "1.3.2")
set(ZLIB_INCLUDE_DIRS
    "${WATERMARK_ZLIB_SOURCE_DIR}"
    "${WATERMARK_THIRD_PARTY_BUILD_ROOT}/zlib-1.3.2/build")
set(ZLIB_LIBRARIES ZLIB::ZLIB)
