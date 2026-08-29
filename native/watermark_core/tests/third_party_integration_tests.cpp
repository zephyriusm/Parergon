#include <nlohmann/json.hpp>
#include <lcms2.h>
#include <png.h>
#include <zlib.h>

int main() {
    const auto document = nlohmann::json::parse(R"({"dependency":"local-third-party"})");
    if (document.at("dependency") != "local-third-party") {
        return 1;
    }

    const char* zlib_version_string = zlibVersion();
    if (zlib_version_string == nullptr || zlib_version_string[0] == '\0') {
        return 2;
    }

    if (png_access_version_number() != PNG_LIBPNG_VER) {
        return 3;
    }

    if (cmsGetEncodedCMMversion() == 0) {
        return 4;
    }

    return 0;
}
