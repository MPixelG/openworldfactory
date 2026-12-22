# The Pipeline
The project consists of 3 main layers. Those 3 layers are separated from each other. 

## Layer 1: The density system
in the first layer, every chunks data gets generated. so its density grid, its materials, etc. this layer is completely cut off from any rendering or unity stuff. so no MonoBehaviors, etc, pure logic. 

## Layer 2: The mesh generation
this layer takes the raw data and generates a mesh from it. later it will also generate transvoxel meshes for those chunks. 

## Layer 3: The rendering
in this layer the mesh data gets drawn.

Important: not every chunk has to be its own graphical object, this is managed by layer 3. 



