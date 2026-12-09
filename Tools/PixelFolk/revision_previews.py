"""Show the clothing-ease and hat hairline correction against saved before art."""
from PIL import Image
from native_layers import PaperDoll, ROOT, read, make_preview

class Comparison:
    def __init__(self):self.engine=PaperDoll()
    def compose(self,look):
        if look.get('_before'):
            return Image.open(ROOT/'sources/history/ease-v1'/(look['id']+'.png')).convert('RGBA')
        return self.engine.compose(look)

def main():
    original=[r for r in read('outfits.json') if r['id'] in ['tang-m','ming-m','qing-m']]
    names={'tang-m':'唐','ming-m':'明','qing-m':'清'}
    looks=[dict(r,_before=before,name=names[r['id']]+(' · 修改前' if before else ' · 修改后'))
           for before in [True,False] for r in original]
    engine=Comparison()
    make_preview(engine,looks,ROOT/'preview_revision.png',cols=3)
    make_preview(engine,looks,ROOT/'preview_hat_hair_v2.png',cols=3,face=True)
    make_preview(engine,original,ROOT/'preview_revised_male.png',cols=3)

if __name__=='__main__':main()
