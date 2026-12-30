# Full Gpu Rebuild
i want to rebuild the whole mesh generation, density generation and stuff like that to work on the gpu. 
This is what i need to change:

## Manager
the manager stores
 - the densities of the 3 * 3 * 3 chunk area around the player. Those are in the highest lod. 
 - the planet renderer (maybe?)

it can send several commands to the gpu, like
 - requesting a specific chunk by its morton code

## Rendering:
the planet renderer stores
 - the lod selector that selects the lods 

and it sends the lods it should render to the gpu.
the render does not store any meshes, just ~20 bytes for every chunk it should render. 


# Change checklist
 [ ] render triangle
 [ ] pass that triangle from a compute shader to the vertex shader
 [ ] make new scene and workspace for testing gpu stuff
 [ ] setup basic compute shader
 [ ] code mc algorithm for the gpu (for now only with fixed densities)
 [ ] basic density field generator on the gpu
 [ ] connect density field generator and mc algorithm
 [ ] chunk struct stuff, with morton code support
 [ ] render a list of chunks by a fixed list of morton codes (generate on the fly)
 [ ] precalculate the layout of the octree, so which nodes are full, empty or mixed (maybe?)
 [ ] test client-server-like system with gpu and cpu
 [ ] make a small command loop, so that the cpu can call commands the gpu executes (like getting a density field of a specified chunk)
 [ ] connect the client sided lod evaluator to the gpu system
