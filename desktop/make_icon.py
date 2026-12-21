import struct,zlib,math
from pathlib import Path
def chunk(n,data):return struct.pack('>I',len(data))+n+data+struct.pack('>I',zlib.crc32(n+data))
def icon(n):
 def sample(x,y):
  a,b=abs(x-32),abs(y-32)
  if max(0,a-17)**2+max(0,b-17)**2>14**2:return (0,0,0,0)
  if (13<x<51 and 23<y<42)or(16<x<48 and 20<y<44):
   if 19<x<45 and y>=34:return (8,64,67,255)
   if (x-42)**2+(y-27)**2<5:return (239,146,68,255)
   return (175,235,221,255)
  if 20<x<44 and 9<y<19:return (255,255,255,255)
  return (7,96,95,255)
 def at(x,y):
  if 21<x<43 and 36<y<54:
   if 25<x<39 and (40<y<42 or 46<y<48):return (16,108,102,255)
   return (255,255,255,255)
  return sample(x,y)
 data=bytearray()
 for y in range(n):
  data.append(0)
  for x in range(n):
   data.extend(at((x+.5)*64/n,(y+.5)*64/n))
 return b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>2I5B',n,n,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(data,9))+chunk(b'IEND',b'')
