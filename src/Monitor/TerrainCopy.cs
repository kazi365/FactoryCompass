namespace FactoryCompass {
    // The ground of a planet for a worker. PlanetRawData.QueryModifiedHeight
    // reads these fields and nothing else. Foundations change the two copied
    // ones, the rest never moves.
    internal static class TerrainCopy {
        internal static PlanetRawData Of(PlanetRawData data){
            return new PlanetRawData(0){precision=data.precision,vertices=data.vertices,indexMap=data.indexMap,
                indexMapPrecision=data.indexMapPrecision,indexMapDataLength=data.indexMapDataLength,
                indexMapFaceStride=data.indexMapFaceStride,indexMapCornerStride=data.indexMapCornerStride,
                heightData=(ushort[])data.heightData.Clone(),modData=data.modData==null?null:(byte[])data.modData.Clone()};
        }
    }
}
