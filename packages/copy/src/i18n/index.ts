import { ar } from './catalogs/ar';
import { ta } from './catalogs/ta';
import { registerCatalog } from './t';

registerCatalog('ar', ar);
registerCatalog('ta', ta);

export * from './languages';
export * from './t';
export { en } from './catalogs/en';
