#include "jpeg_encode_bridge.h"

#include <limits.h>
#include <setjmp.h>
#include <stddef.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "jerror.h"
#include "jpeglib.h"

#define WATERMARK_JPEG_RGB_COMPONENTS 3
#define WATERMARK_JPEG_OUTPUT_CHUNK_SIZE 4096

typedef struct WatermarkJpegErrorManager {
    jmp_buf               jump_buffer;
    struct jpeg_error_mgr base;
    char                  message[JMSG_LENGTH_MAX];
} WatermarkJpegErrorManager;

typedef struct WatermarkJpegEncoderState {
    struct jpeg_compress_struct compressor;
    WatermarkJpegErrorManager   error_manager;
    struct jpeg_destination_mgr destination;
    int                         is_created;
    unsigned char              *output_data;
    size_t                      output_size;
    size_t                      output_capacity;
    JOCTET                      output_chunk[WATERMARK_JPEG_OUTPUT_CHUNK_SIZE];
} WatermarkJpegEncoderState;

static void watermark_jpeg_set_error_message(char       *destination,
                                             size_t      destination_capacity,
                                             const char *message)
{
    size_t message_length = 0;

    if (destination == NULL || destination_capacity == 0) {
        return;
    }

    if (message == NULL || message[0] == '\0') {
        message = "JPEG encoder failed.";
    }

    while (message[message_length] != '\0' && message_length + 1 < destination_capacity) {
        ++message_length;
    }

    memcpy(destination, message, message_length);
    destination[message_length] = '\0';
}

static void watermark_jpeg_error_exit(j_common_ptr compressor)
{
    WatermarkJpegErrorManager *error_manager =
        (WatermarkJpegErrorManager *)((unsigned char *)compressor->err
                                      - offsetof(WatermarkJpegErrorManager, base));

    (*compressor->err->format_message)(compressor, error_manager->message);
    longjmp(error_manager->jump_buffer, 1);
}

static void watermark_jpeg_encoder_state_destroy(WatermarkJpegEncoderState *state)
{
    if (state == NULL) {
        return;
    }

    if (state->is_created) {
        jpeg_destroy_compress(&state->compressor);
    }

    free(state->output_data);
    free(state);
}

static int watermark_jpeg_checked_multiply(size_t left, size_t right, size_t *product)
{
    if (product == NULL || (left != 0 && right > ((size_t)-1) / left)) {
        return 0;
    }

    *product = left * right;
    return 1;
}

static int watermark_jpeg_checked_add(size_t left, size_t right, size_t *sum)
{
    if (sum == NULL || right > ((size_t)-1) - left) {
        return 0;
    }

    *sum = left + right;
    return 1;
}

static int watermark_jpeg_append_output(WatermarkJpegEncoderState *state,
                                        const unsigned char       *data,
                                        size_t                     length)
{
    size_t         required_capacity;
    size_t         new_capacity;
    unsigned char *resized_data;

    if (state == NULL || (data == NULL && length != 0)
        || !watermark_jpeg_checked_add(state->output_size, length, &required_capacity)) {
        return 0;
    }

    if (required_capacity <= state->output_capacity) {
        if (length != 0) {
            memcpy(state->output_data + state->output_size, data, length);
        }
        state->output_size = required_capacity;
        return 1;
    }

    new_capacity =
        state->output_capacity == 0 ? WATERMARK_JPEG_OUTPUT_CHUNK_SIZE : state->output_capacity;
    while (new_capacity < required_capacity) {
        if (new_capacity > ((size_t)-1) / 2) {
            new_capacity = required_capacity;
            break;
        }

        new_capacity *= 2;
    }

    resized_data = (unsigned char *)realloc(state->output_data, new_capacity);
    if (resized_data == NULL) {
        return 0;
    }

    state->output_data     = resized_data;
    state->output_capacity = new_capacity;
    if (length != 0) {
        memcpy(state->output_data + state->output_size, data, length);
    }
    state->output_size = required_capacity;
    return 1;
}

static void watermark_jpeg_destination_initialize(j_compress_ptr compressor)
{
    WatermarkJpegEncoderState *state = (WatermarkJpegEncoderState *)compressor->client_data;

    state->destination.next_output_byte = state->output_chunk;
    state->destination.free_in_buffer   = WATERMARK_JPEG_OUTPUT_CHUNK_SIZE;
}

static boolean watermark_jpeg_destination_empty(j_compress_ptr compressor)
{
    WatermarkJpegEncoderState *state = (WatermarkJpegEncoderState *)compressor->client_data;

    if (!watermark_jpeg_append_output(
            state, state->output_chunk, WATERMARK_JPEG_OUTPUT_CHUNK_SIZE)) {
        ERREXIT1(compressor, JERR_OUT_OF_MEMORY, 10);
    }

    state->destination.next_output_byte = state->output_chunk;
    state->destination.free_in_buffer   = WATERMARK_JPEG_OUTPUT_CHUNK_SIZE;
    return TRUE;
}

static void watermark_jpeg_destination_terminate(j_compress_ptr compressor)
{
    WatermarkJpegEncoderState *state = (WatermarkJpegEncoderState *)compressor->client_data;
    const size_t data_count = WATERMARK_JPEG_OUTPUT_CHUNK_SIZE - state->destination.free_in_buffer;

    if (!watermark_jpeg_append_output(state, state->output_chunk, data_count)) {
        ERREXIT1(compressor, JERR_OUT_OF_MEMORY, 11);
    }
}

static void watermark_jpeg_set_memory_destination(WatermarkJpegEncoderState *state)
{
    state->destination.init_destination    = watermark_jpeg_destination_initialize;
    state->destination.empty_output_buffer = watermark_jpeg_destination_empty;
    state->destination.term_destination    = watermark_jpeg_destination_terminate;
    state->compressor.client_data          = state;
    state->compressor.dest                 = &state->destination;
}

static WatermarkJpegEncodeStatus watermark_jpeg_reject_invalid_input(char  *error_message,
                                                                     size_t error_message_capacity,
                                                                     const char *message)
{
    watermark_jpeg_set_error_message(error_message, error_message_capacity, message);
    return WATERMARK_JPEG_ENCODE_STATUS_INVALID_INPUT;
}

WatermarkJpegEncodeStatus watermark_jpeg_encode_rgb8(const unsigned char *pixels,
                                                     size_t               width,
                                                     size_t               height,
                                                     size_t               row_stride,
                                                     int                  quality,
                                                     const unsigned char *icc_data,
                                                     size_t               icc_size,
                                                     unsigned char      **output_data,
                                                     size_t              *output_size,
                                                     char                *error_message,
                                                     size_t               error_message_capacity)
{
    WatermarkJpegEncoderState *state;
    size_t                     minimum_row_stride = 0;
    size_t                     last_row_offset    = 0;
    unsigned char             *completed_data;
    size_t                     completed_size;

    if (output_data == NULL || output_size == NULL) {
        return watermark_jpeg_reject_invalid_input(
            error_message, error_message_capacity, "JPEG encoded output storage is required.");
    }

    *output_data = NULL;
    *output_size = 0;

    if (pixels == NULL || width == 0 || height == 0) {
        return watermark_jpeg_reject_invalid_input(
            error_message,
            error_message_capacity,
            "JPEG input pixels and dimensions must be available.");
    }

    if (quality < 0 || quality > 100) {
        return watermark_jpeg_reject_invalid_input(
            error_message, error_message_capacity, "JPEG quality must be between 0 and 100.");
    }

    if ((icc_data == NULL && icc_size != 0) || icc_size > UINT_MAX) {
        return watermark_jpeg_reject_invalid_input(
            error_message,
            error_message_capacity,
            "JPEG ICC profile data is invalid or exceeds libjpeg-turbo limits.");
    }

    if (!watermark_jpeg_checked_multiply(width, WATERMARK_JPEG_RGB_COMPONENTS, &minimum_row_stride)
        || row_stride < minimum_row_stride
        || (height > 1
            && !watermark_jpeg_checked_multiply(height - 1, row_stride, &last_row_offset))) {
        return watermark_jpeg_reject_invalid_input(
            error_message,
            error_message_capacity,
            "JPEG input row layout exceeds the native address space.");
    }

    (void)last_row_offset;

    if (width > JPEG_MAX_DIMENSION || height > JPEG_MAX_DIMENSION || width > UINT_MAX
        || height > UINT_MAX) {
        return watermark_jpeg_reject_invalid_input(
            error_message, error_message_capacity, "JPEG dimensions exceed libjpeg-turbo limits.");
    }

    state = (WatermarkJpegEncoderState *)calloc(1, sizeof(WatermarkJpegEncoderState));
    if (state == NULL) {
        watermark_jpeg_set_error_message(error_message,
                                         error_message_capacity,
                                         "Not enough memory to initialize the JPEG encoder.");
        return WATERMARK_JPEG_ENCODE_STATUS_ENCODE_FAILED;
    }

    if (setjmp(state->error_manager.jump_buffer) != 0) {
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, state->error_manager.message);
        watermark_jpeg_encoder_state_destroy(state);
        return WATERMARK_JPEG_ENCODE_STATUS_ENCODE_FAILED;
    }

    state->compressor.err                = jpeg_std_error(&state->error_manager.base);
    state->error_manager.base.error_exit = watermark_jpeg_error_exit;
    jpeg_create_compress(&state->compressor);
    state->is_created = 1;

    /*
     * This is a libjpeg memory destination, rather than a FILE destination.
     * A local destination manager owns all reallocations so error_exit can
     * release them safely after longjmp. jpeg_mem_dest() leaves an internal
     * replacement buffer inaccessible when compression fails mid-stream.
     */
    watermark_jpeg_set_memory_destination(state);
    state->compressor.image_width      = (JDIMENSION)width;
    state->compressor.image_height     = (JDIMENSION)height;
    state->compressor.input_components = WATERMARK_JPEG_RGB_COMPONENTS;
    state->compressor.in_color_space   = JCS_RGB;

    jpeg_set_defaults(&state->compressor);
    jpeg_set_quality(&state->compressor, quality, TRUE);
    jpeg_start_compress(&state->compressor, TRUE);

    if (icc_data != NULL && icc_size != 0) {
        jpeg_write_icc_profile(
            &state->compressor, (const JOCTET *)icc_data, (unsigned int)icc_size);
    }

    while (state->compressor.next_scanline < state->compressor.image_height) {
        JSAMPROW row = (JSAMPROW)(pixels + ((size_t)state->compressor.next_scanline * row_stride));
        if (jpeg_write_scanlines(&state->compressor, &row, 1) != 1) {
            watermark_jpeg_set_error_message(
                error_message,
                error_message_capacity,
                "JPEG compression stopped before all pixel rows were written.");
            watermark_jpeg_encoder_state_destroy(state);
            return WATERMARK_JPEG_ENCODE_STATUS_ENCODE_FAILED;
        }
    }

    jpeg_finish_compress(&state->compressor);
    jpeg_destroy_compress(&state->compressor);
    state->is_created = 0;

    completed_data         = state->output_data;
    completed_size         = state->output_size;
    state->output_data     = NULL;
    state->output_size     = 0;
    state->output_capacity = 0;
    free(state);

    if (completed_data == NULL || completed_size == 0) {
        free(completed_data);
        watermark_jpeg_set_error_message(
            error_message, error_message_capacity, "JPEG compression produced no output.");
        return WATERMARK_JPEG_ENCODE_STATUS_ENCODE_FAILED;
    }

    *output_data = completed_data;
    *output_size = completed_size;
    return WATERMARK_JPEG_ENCODE_STATUS_SUCCESS;
}

void watermark_jpeg_encoded_buffer_free(unsigned char *data)
{
    free(data);
}
