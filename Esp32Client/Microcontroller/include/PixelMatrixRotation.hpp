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

#pragma once

#include <stdint.h>

namespace IotZoo
{
    // Dimensions are physical rows and columns; indices use right-origin zigzag rows.
    inline uint32_t rotatePixelMatrixIndex(uint32_t index, uint32_t physicalRows, uint32_t physicalCols, unsigned int rotation)
    {
        const uint32_t logicalCols = (rotation == 90 || rotation == 270) ? physicalRows : physicalCols;
        const uint32_t row = index / logicalCols;
        const uint32_t offset = index % logicalCols;
        const uint32_t col = (row % 2 == 0) ? logicalCols - 1 - offset : offset;
        uint32_t physicalRow = row;
        uint32_t physicalCol = col;

        switch (rotation)
        {
        case 90:
            physicalRow = col;
            physicalCol = physicalCols - 1 - row;
            break;
        case 180:
            physicalRow = physicalRows - 1 - row;
            physicalCol = physicalCols - 1 - col;
            break;
        case 270:
            physicalRow = physicalRows - 1 - col;
            physicalCol = row;
            break;
        }
        const uint32_t physicalOffset = (physicalRow % 2 == 0) ? physicalCols - 1 - physicalCol : physicalCol;
        return physicalRow * physicalCols + physicalOffset;
    }
}
