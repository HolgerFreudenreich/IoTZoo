// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \/ /       / / / __ \/ __ /
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\____/_/       /____|____/\____/   P L A Y G R O U N D
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2027 Holger Freudenreich under the MIT license
// --------------------------------------------------------------------------------------------------------------------

#include <unity.h>
#include <stdexcept>
#include <iostream>
#include "PixelMatrixRotation.hpp"


int add(int a, int b)
{
    return a + b;
}

int subtract(int a, int b)
{
    return a - b;
}

int multiply(int a, int b)
{
    return a * b;
}

int divide(int a, int b)
{
    if (b == 0)
    {
        throw std::invalid_argument("Division by zero");
    }
    return a / b;
}

void test_add(void)
{
    TEST_ASSERT_EQUAL(5, add(2, 3));
}

void test_subtract(void)
{
    TEST_ASSERT_EQUAL(1, subtract(3, 2));
}

void test_multiply(void)
{
    TEST_ASSERT_EQUAL(6, multiply(2, 3));
}

void test_divide(void)
{
    TEST_ASSERT_EQUAL(2, divide(6, 3));
    TEST_ASSERT_EQUAL(6, divide(6, 1));
    TEST_ASSERT_EQUAL(6, divide(36, 6));
}

void test_pixel_matrix_rotation_rectangular(void)
{
    const uint32_t expected[][6] = {
        {0, 1, 2, 3, 4, 5},
        {5, 0, 1, 4, 3, 2},
        {3, 4, 5, 0, 1, 2},
        {2, 3, 4, 1, 0, 5},
    };
    const uint32_t expectedTall[][6] = {
        {0, 1, 2, 3, 4, 5},
        {4, 3, 0, 1, 2, 5},
        {5, 4, 3, 2, 1, 0},
        {1, 2, 5, 4, 3, 0},
    };
    const unsigned int rotations[] = {0, 90, 180, 270};
    for (unsigned int rotation = 0; rotation < 4; ++rotation)
    {
        for (uint32_t index = 0; index < 6; ++index)
        {
            TEST_ASSERT_EQUAL_UINT32(expected[rotation][index], IotZoo::rotatePixelMatrixIndex(index, 2, 3, rotations[rotation]));
            TEST_ASSERT_EQUAL_UINT32(expectedTall[rotation][index], IotZoo::rotatePixelMatrixIndex(index, 3, 2, rotations[rotation]));
        }
    }
}

void test_pixel_matrix_rotation_alarm_positions(void)
{
    TEST_ASSERT_EQUAL_UINT32(28, IotZoo::rotatePixelMatrixIndex(27, 8, 8, 90));
    TEST_ASSERT_EQUAL_UINT32(43, IotZoo::rotatePixelMatrixIndex(34, 8, 8, 90));
}

void setup()
{
    // set stuff up here
    UNITY_BEGIN();
    RUN_TEST(test_pixel_matrix_rotation_rectangular);
    RUN_TEST(test_pixel_matrix_rotation_alarm_positions);
    RUN_TEST(test_add);
    RUN_TEST(test_subtract);
    RUN_TEST(test_multiply);
    RUN_TEST(test_divide);
    UNITY_END();
}

void loop()
{
    // clean stuff up here
}
