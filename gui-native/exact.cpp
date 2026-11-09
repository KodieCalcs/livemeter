// FreeType BASIC layout/raster contract matches Pillow12.3.0 _imagingft.c.
// Preserve third-party licenses in the package; no Python runtime is required.
#include <ft2build.h>
#include FT_FREETYPE_H
#include FT_GLYPH_H
#include <vector>
#include <cstdint>
#include <cmath>
#include <algorithm>
#include <cstring>
#define API extern "C" __declspec(dllexport)
static int pixel(long x){return (int)(((x+32)&-64)>>6);}
struct Font {FT_Library library;FT_Face face;};
struct Metrics {int x,y,width,height,ascender,descender;long long advance;};
struct Glyph {FT_UInt index;long advance;};
API void* lm_font_open(const char* filename,double size){
 auto f=new Font{};if(FT_Init_FreeType(&f->library)){delete f;return nullptr;}
 if(FT_New_Face(f->library,filename,0,&f->face)){FT_Done_FreeType(f->library);delete f;return nullptr;}
 FT_Size_RequestRec req{};req.type=FT_SIZE_REQUEST_TYPE_NOMINAL;req.width=req.height=(FT_Long)(size*64);
 if(FT_Request_Size(f->face,&req)){FT_Done_Face(f->face);FT_Done_FreeType(f->library);delete f;return nullptr;}return f;
}
API void lm_font_close(void* raw){auto f=(Font*)raw;if(f){FT_Done_Face(f->face);FT_Done_FreeType(f->library);delete f;}}
static int layout(Font*f,const uint32_t* text,int count,std::vector<Glyph>& glyphs,Metrics& m){
 FT_UInt last=0;glyphs.resize(count);for(int i=0;i<count;i++){
  auto index=FT_Get_Char_Index(f->face,text[i]);if(FT_Load_Glyph(f->face,index,FT_LOAD_DEFAULT))return -2;
  if(FT_HAS_KERNING(f->face)&&last&&index){FT_Vector delta{};if(!FT_Get_Kerning(f->face,last,index,FT_KERNING_DEFAULT,&delta))glyphs[i-1].advance+=pixel(delta.x);}
  glyphs[i]={index,f->face->glyph->metrics.horiAdvance};last=index;
 }
 long pos=0;int xmin=0,xmax=0,ymin=0,ymax=0;
 for(auto &info:glyphs){int x=pixel(pos);pos+=info.advance;xmax=std::max(xmax,pixel(pos));if(FT_Load_Glyph(f->face,info.index,FT_LOAD_DEFAULT))return -3;
  FT_Glyph glyph;if(FT_Get_Glyph(f->face->glyph,&glyph))return -4;FT_BBox box;FT_Glyph_Get_CBox(glyph,FT_GLYPH_BBOX_PIXELS,&box);FT_Done_Glyph(glyph);
  xmin=std::min(xmin,(int)box.xMin+x);xmax=std::max(xmax,(int)box.xMax+x);ymin=std::min(ymin,(int)box.yMin);ymax=std::max(ymax,(int)box.yMax);
 }
 m={xmin,count?pixel(f->face->size->metrics.ascender)-ymax:0,xmax-xmin,ymax-ymin,pixel(f->face->size->metrics.ascender),-pixel(f->face->size->metrics.descender),pos};return 0;
}
API int lm_font_measure(void* raw,const uint32_t* text,int count,Metrics* result){if(!raw||!result||count<0||count>65536)return -1;std::vector<Glyph> glyphs;return layout((Font*)raw,text,count,glyphs,*result);}
static int mul255(int a,int b){int t=a*b+128;return ((t>>8)+t)>>8;}
API int lm_font_render(void* raw,const uint32_t* text,int count,float xstart,float ystart,uint8_t* dst,int width,int height,int stride,Metrics* result){
 if(!raw||!result||count<0||count>65536)return -1;auto f=(Font*)raw;std::vector<Glyph> glyphs;int e=layout(f,text,count,glyphs,*result);if(e)return e;
 int w=result->width+(int)std::ceil(xstart),h=result->height+(int)std::ceil(ystart);if(!dst)return 0;if(width<w||height<h||stride<width)return -5;std::memset(dst,0,(size_t)stride*height);
 long x=0;int xmin=0,ymax=0;for(auto &info:glyphs){int px=pixel(x);if(FT_Load_Glyph(f->face,info.index,FT_LOAD_DEFAULT|FT_LOAD_RENDER))return -6;xmin=std::min(xmin,f->face->glyph->bitmap_left+px);ymax=std::max(ymax,f->face->glyph->bitmap_top);x+=info.advance;}
 x=(long)std::round((-xmin+xstart)*64);long y=(long)std::round((-ymax-ystart)*64);
 for(auto &info:glyphs){int px=pixel(x),py=pixel(y);if(FT_Load_Glyph(f->face,info.index,FT_LOAD_DEFAULT|FT_LOAD_RENDER))return -7;auto slot=f->face->glyph;auto &bitmap=slot->bitmap;int xx=px+slot->bitmap_left,yy=-(py+slot->bitmap_top);
  if(bitmap.pixel_mode!=FT_PIXEL_MODE_GRAY&&bitmap.rows)return -8;
  for(unsigned row=0;row<bitmap.rows;row++){int dy=yy+(int)row;if(dy<0||dy>=height)continue;auto source=bitmap.buffer+row*bitmap.pitch;
   for(unsigned col=0;col<bitmap.width;col++){int dx=xx+(int)col;if(dx<0||dx>=width)continue;int alpha=source[col];auto &v=dst[dy*stride+dx];v=(uint8_t)std::min(255,alpha+mul255(v,255-alpha));}
  }x+=info.advance;
 }return 0;
}
