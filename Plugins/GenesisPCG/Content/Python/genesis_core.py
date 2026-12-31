"""Geometry in centimetres. Faces use Unreal clockwise winding."""
import math
import random
import struct
import zlib
from pathlib import Path


def png_mask(path):
    data = Path(path).read_bytes()
    if data[:8] != b'\x89PNG\r\n\x1a\n':
        raise ValueError('Expected PNG')
    compressed = bytearray()
    i = 8
    while i < len(data):
        size, tag = struct.unpack_from('>I4s', data, i)
        chunk = data[i+8:i+8+size]
        i += size + 12
        if tag == b'IHDR':
            w, h, depth, kind, _, _, interlace = struct.unpack('>IIBBBBB', chunk)
            if depth != 8 or kind not in (0, 2, 4, 6) or interlace or min(w,h)<2 or w*h>262144:
                raise ValueError('Use non-interlaced 8-bit grayscale/RGB PNG, up to 262144 pixels')
            stride = {0:1, 2:3, 4:2, 6:4}[kind]
        elif tag == b'IDAT':
            compressed.extend(chunk)
        elif tag == b'IEND':
            break
    length = w*stride
    raw = zlib.decompressobj().decompress(compressed, (length+1)*h+1)
    if len(raw) != (length+1)*h:
        raise ValueError('Invalid PNG scanlines')
    prev = bytearray(length)
    mask = []
    for y in range(h):
        start = y*(length+1)
        mode = raw[start]
        row = bytearray(raw[start+1:start+1+length])
        for x in range(length):
            a = row[x-stride] if x>=stride else 0
            b = prev[x]
            c = prev[x-stride] if x>=stride else 0
            p = a+b-c
            paeth = min((a,b,c), key=lambda v:abs(p-v)) if mode==4 else 0
            row[x] = (row[x]+(0,a,b,(a+b)//2,paeth)[mode]) & 255
        mask.extend(v>=128 for v in row[::stride])
        prev = row
    return w,h,mask


def wall(points, thickness, height, closed=True, sample=None, step=50):
    pts = [tuple(p) for p in points]
    if pts and pts[0]==pts[-1]:
        pts.pop()
    n = len(pts)
    if n < (3 if closed else 2) or min(height, thickness, step)<=0:
        raise ValueError('Invalid path or dimensions')
    edges = n if closed else n-1
    normals = []
    for i in range(edges):
        x,y,z = pts[i]
        X,Y,Z = pts[(i+1)%n]
        d = math.hypot(X-x,Y-y)
        if d<0.01:
            raise ValueError('Duplicate XY point')
        normals.append(((y-Y)/d,(X-x)/d))
    sections = []
    for i,(x,y,z) in enumerate(pts):
        a = normals[i-1] if closed or i else normals[0]
        b = normals[i%edges] if closed or i<edges else a
        f = 1+a[0]*b[0]+a[1]*b[1]
        if f < 0.125:
            raise ValueError('Corner too acute. Round it or split the path.')
        sections.append([(x+s*(a[0]+b[0])/f,y+s*(a[1]+b[1])/f,z)
                         for s in (-thickness/2,thickness/2)])
    vertices, faces, colors = [],[],[]
    def quad(a,b,c,d):
        faces.extend([(a,c,b),(a,d,c)])
    for i in range(edges):
        j = (i+1)%n
        count = math.ceil(math.dist(pts[i][:2],pts[j][:2])/step)
        for k in range(count + int(not closed and i==edges-1)):
            for a,b in zip(sections[i],sections[j]):
                x,y,z = [v+(u-v)*k/count for v,u in zip(a,b)]
                if sample:
                    z = sample(x,y,z)
                vertices.extend([(x,y,z),(x,y,z+height)])
                colors.extend([(0.37,0.22,0.12),(0.72,0.51,0.30)])
    for i in range(0,len(vertices)-(0 if closed else 4),4):
        j = (i+4)%len(vertices)
        quad(i,j,j+1,i+1)
        quad(i+2,i+3,j+3,j+2)
        quad(i+1,j+1,j+3,i+3)
        quad(i,i+2,j+2,j)
    if not closed:
        i = len(vertices)-4
        quad(0,1,3,2)
        quad(i,i+2,i+3,i+1)
    return vertices,faces,colors


def pavement(path, width, seed, probability, tile=0):
    w,h,mask = png_mask(path)
    if width<=0 or not 0<=probability<=1 or not any(mask):
        raise ValueError('Check width, crack probability and white stone regions')
    pitch = width/(w-1)
    def neighbors(i):
        if i%w: yield i-1
        if i%w<w-1: yield i+1
        if i>=w: yield i-w
        if i<w*(h-1): yield i+w

    labels = [-1]*(w*h)
    heights = [-0.9]*(w*h)
    colors = [(0.125,0.082,0.049)]*(w*h)
    signatures = set()
    stones = 0
    for start in range(w*h):
        if not mask[start] or labels[start]>=0:
            continue
        group = [start]
        labels[start] = start
        for i in group:
            for j in neighbors(i):
                if mask[j] and labels[j]<0:
                    labels[j] = start
                    group.append(j)
        stones += 1
        rng = random.Random(f'{seed}/{tile}/{start}')
        level = rng.uniform(-0.15,0.25)
        tone = rng.uniform(0.32,0.65)
        edge = []
        for i in group:
            rim = any(not mask[j] for j in neighbors(i))
            if rim: edge.append(i)
            heights[i] = level - (rng.uniform(.14,.37) if rim else 0)
            v = tone*rng.uniform(.94,1.06)
            colors[i] = (v,v*.87,v*.68)
        if len(group)<30 or not edge or rng.random()>=probability:
            continue
        cx = sum(i%w for i in group)/len(group)
        cy = sum(i//w for i in group)/len(group)
        for attempt in range(24):
            p = rng.choice(edge)
            x,y = p%w,p//w
            angle = math.atan2(cy-y,cx-x)+rng.uniform(-.6,.6)
            trace = set()
            for _ in range(int(math.sqrt(len(group))*rng.uniform(.8,2.1))):
                ix,iy = round(x),round(y)
                i = ix+iy*w
                if not (0<=ix<w and 0<=iy<h and labels[i]==start): break
                trace.add(i)
                angle += rng.uniform(-.52,.52)
                x += math.cos(angle)*.85
                y += math.sin(angle)*.85
            key = tuple(sorted(i-min(trace) for i in trace))
            if len(trace)>=5 and key not in signatures:
                signatures.add(key)
                for i in trace:
                    heights[i] -= rng.uniform(.26,.64)
                    colors[i] = (.055,.035,.021)
                break
    verts = [(i%w*pitch,i//w*pitch,z) for i,z in enumerate(heights)]
    faces = []
    for y in range(h-1):
        for i in range(y*w,y*w+w-1):
            faces.extend([(i,i+w,i+1),(i+1,i+w,i+w+1)])
    return (verts,faces,colors), (stones,len(signatures))
