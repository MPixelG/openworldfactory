# Layer 3: Rendering

The biggest problem when rendering the chunks is the count of the draw calls. Since the number of chunks can easily be over 5k, sending one draw call per material per chunk, we really quickly get really low framerates. the number of triangles is actually way less important than the number of draw calls. So this layers task is packing as much data as possible into each draw call. the goal is having below ~30 draw calls per frame. without any optimisations its easily over 20k draw calls. 
